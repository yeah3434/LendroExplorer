using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.Core.Text;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Search;

public sealed class SearchService
{
    private const int PrefixLimit = 1500;
    private const int ContainsLimit = 20000;
    private const int LiveLimit = 20000;

    private readonly IndexDatabase _database;
    private readonly Indexer _indexer;
    private readonly ItemFactory _factory;
    private readonly ConfigStore _config;

    public SearchService(IndexDatabase database, Indexer indexer, ItemFactory factory, ConfigStore config)
    {
        _database = database;
        _indexer = indexer;
        _factory = factory;
        _config = config;
    }

    public Indexer Indexer => _indexer;

    public async IAsyncEnumerable<IReadOnlyList<FileItem>> SearchAsync(Location location, ListingOptions options, Action<string?> report, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var parsed = QueryParser.Parse(location.Query, now, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
        var scope = location.Path.Length > 0 ? PathText.Normalize(location.Path) : null;
        if (scope is not null && parsed.InFolder is null)
        {
            parsed = parsed with { InFolder = scope.TrimEnd('\\') };
        }

        if (!QueryEvaluator.TryCreate(parsed, out var evaluator) || evaluator is null)
        {
            report(Loc.Get("Search_InvalidRegex"));
            yield break;
        }

        if (parsed.IsEmpty)
        {
            yield break;
        }

        var channel = Channel.CreateUnbounded<IReadOnlyList<FileItem>>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var useIndex = CanUseIndex(parsed.InFolder);
        var stopwatch = Stopwatch.StartNew();
        var producer = Task.Run(() =>
        {
            try
            {
                if (useIndex)
                {
                    QueryIndex(parsed, options, channel.Writer, cancellationToken);
                }
                else
                {
                    var roots = parsed.InFolder is { } folder
                        ? [PathText.Normalize(folder)]
                        : NormalizedRoots();
                    WalkLive(roots, evaluator, options, channel.Writer, cancellationToken);
                }

                channel.Writer.TryComplete();
            }
            catch (OperationCanceledException)
            {
                channel.Writer.TryComplete();
            }
            catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("La búsqueda falló", exception);
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        if (!useIndex)
        {
            report(parsed.InFolder is null && !_config.Current.Search.IndexingEnabled ? Loc.Get("Search_IndexDisabled") : Loc.Get("Search_LiveFolder"));
        }
        else if (!_indexer.IsComplete)
        {
            report(Loc.Get("Search_IndexBuilding"));
        }

        var total = 0;
        await foreach (var batch in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(true))
        {
            total += batch.Count;
            yield return batch;
        }

        await producer.ConfigureAwait(true);
        var summary = Loc.Format("Search_Done", total.ToString("N0", CultureInfo.CurrentCulture), stopwatch.ElapsedMilliseconds.ToString(CultureInfo.CurrentCulture));
        if (!useIndex && parsed.InFolder is null && !_config.Current.Search.IndexingEnabled)
        {
            summary = Loc.Get("Search_IndexDisabled") + "  ·  " + summary;
        }
        else if (useIndex && !_indexer.IsComplete)
        {
            summary = Loc.Get("Search_IndexBuilding") + "  ·  " + summary;
        }

        report(summary);
    }

    private bool CanUseIndex(string? folder)
    {
        if (!_config.Current.Search.IndexingEnabled || !_indexer.HasData || !File.Exists(_database.Path))
        {
            return false;
        }

        return folder is null || _indexer.Covers(folder);
    }

    private List<string> NormalizedRoots()
    {
        return _config.Current.Search.Roots
            .Select(root => PathText.Normalize(Environment.ExpandEnvironmentVariables(root)))
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void QueryIndex(SearchQuery query, ListingOptions options, ChannelWriter<IReadOnlyList<FileItem>> writer, CancellationToken cancellationToken)
    {
        using var connection = _database.OpenConnection(readOnly: true);
        var seen = new HashSet<long>();
        var nowUtc = DateTime.UtcNow;
        var terms = query.Terms;

        var prefixStages = SearchSqlBuilder.Build(query, PrefixLimit);
        var wideStages = SearchSqlBuilder.Build(query, ContainsLimit);
        var stages = prefixStages
            .Select((stage, index) => stage.Kind == SqlStageKind.Prefix ? stage : wideStages[index])
            .ToList();
        foreach (var stage in stages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var command = connection.CreateCommand();
            command.CommandText = stage.Sql;
            foreach (var (name, value) in stage.Parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    command.Cancel();
                }
                catch (InvalidOperationException)
                {
                }
            });

            var batch = new List<FileItem>(256);
            var watch = Stopwatch.StartNew();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                if (!seen.Add(id))
                {
                    continue;
                }

                var name = reader.GetString(1);
                var directory = reader.GetString(2);
                var size = reader.GetInt64(3);
                var modified = reader.GetInt64(4);
                var attributes = (uint)reader.GetInt64(5);

                var item = CreateItem(directory, name, size, modified, attributes, options);
                if (item is null)
                {
                    continue;
                }

                var tier = terms.Count == 0 ? MatchTier.Substring : NameRanker.Classify(TextFolding.Fold(name), terms);
                item.Score = NameRanker.Score(tier, item.IsFolder, item.Modified.ToUniversalTime(), nowUtc, name.Length) + FolderBoost(directory);
                batch.Add(item);

                if (batch.Count >= 400 || watch.ElapsedMilliseconds > 60)
                {
                    writer.TryWrite(batch);
                    batch = new List<FileItem>(512);
                    watch.Restart();
                }
            }

            if (batch.Count > 0)
            {
                writer.TryWrite(batch);
            }
        }
    }

    private static double FolderBoost(string directory)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0 && PathText.IsSameOrChild(profile, directory))
        {
            return 60;
        }

        return directory.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase) || directory.Contains(@"\node_modules", StringComparison.OrdinalIgnoreCase) ? -80 : 0;
    }

    private FileItem? CreateItem(string directory, string name, long size, long modified, uint attributes, ListingOptions options)
    {
        var raw = new RawEntry(name, attributes, size, modified, 0, 0);
        if (!ItemFactory.IsVisible(raw, options))
        {
            return null;
        }

        var item = _factory.FromRaw(directory, raw, options, _factory.IsUnderCloudRoot(directory));
        return ItemFactory.WithLocation(item, directory, null, options);
    }

    private void WalkLive(IReadOnlyList<string> roots, QueryEvaluator evaluator, ListingOptions options, ChannelWriter<IReadOnlyList<FileItem>> writer, CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var terms = evaluator.Query.Terms;
        var exclusions = new ExclusionMatcher(_config.Current.Search.Exclusions);
        var pending = new Stack<string>();
        foreach (var root in roots.Reverse())
        {
            pending.Push(root);
        }

        var batch = new List<FileItem>(256);
        var watch = Stopwatch.StartNew();
        var found = 0;
        while (pending.Count > 0 && found < LiveLimit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            var underCloud = _factory.IsUnderCloudRoot(directory);
            var subdirectories = new List<string>();
            foreach (var raw in FileSystemEnumerator.Enumerate(directory, cancellationToken))
            {
                var path = PathText.Combine(directory, raw.Name);
                if (raw.IsDirectory && !raw.IsLinkLoopRisk && !exclusions.IsExcluded(path, raw.Name))
                {
                    subdirectories.Add(path);
                }

                if (!ItemFactory.IsVisible(raw, options))
                {
                    continue;
                }

                var modifiedLocal = raw.LastWriteTime > 0 ? DateTime.FromFileTimeUtc(raw.LastWriteTime).ToLocalTime() : DateTime.MinValue;
                if (!evaluator.Matches(raw.Name, raw.IsDirectory, raw.Size, modifiedLocal))
                {
                    continue;
                }

                var item = ItemFactory.WithLocation(_factory.FromRaw(directory, raw, options, underCloud), directory, null, options);
                var tier = terms.Count == 0 ? MatchTier.Substring : NameRanker.Classify(TextFolding.Fold(raw.Name), terms);
                item.Score = NameRanker.Score(tier, item.IsFolder, item.Modified.ToUniversalTime(), nowUtc, raw.Name.Length) + FolderBoost(directory);
                batch.Add(item);
                found++;
            }

            for (var index = subdirectories.Count - 1; index >= 0; index--)
            {
                pending.Push(subdirectories[index]);
            }

            if (batch.Count > 0 && (batch.Count >= 300 || watch.ElapsedMilliseconds > 120))
            {
                writer.TryWrite(batch);
                batch = new List<FileItem>(256);
                watch.Restart();
            }
        }

        if (batch.Count > 0)
        {
            writer.TryWrite(batch);
        }
    }
}
