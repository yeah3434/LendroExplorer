using System.Runtime.InteropServices;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public sealed record MediaProperties(
    TimeSpan? Duration,
    string? Title,
    string? Artist,
    string? Album,
    uint? Year,
    uint? Width,
    uint? Height,
    uint? Bitrate,
    double? FrameRate,
    string? Dimensions);

public static class ShellPropertyReader
{
    private static readonly Guid MediaFormat = new("64440490-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid VideoFormat = new("64440491-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid MusicFormat = new("56A3372E-CE9C-11D2-9F0E-006097C686F6");
    private static readonly Guid SummaryFormat = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
    private static readonly Guid ImageFormat = new("6444048F-4C8B-11D1-8B70-080036B11A03");

    private static readonly PropertyKey Duration = new(MediaFormat, 3);
    private static readonly PropertyKey Bitrate = new(MediaFormat, 4);
    private static readonly PropertyKey FrameWidth = new(VideoFormat, 3);
    private static readonly PropertyKey FrameHeight = new(VideoFormat, 4);
    private static readonly PropertyKey FrameRate = new(VideoFormat, 6);
    private static readonly PropertyKey Artist = new(MusicFormat, 2);
    private static readonly PropertyKey Album = new(MusicFormat, 4);
    private static readonly PropertyKey Year = new(MusicFormat, 5);
    private static readonly PropertyKey Title = new(SummaryFormat, 2);
    private static readonly PropertyKey Dimensions = new(ImageFormat, 13);

    public static MediaProperties? Read(string path)
    {
        var item = ComHelpers.CreateItem(path);
        if (item is null)
        {
            return null;
        }

        try
        {
            if (item is not IShellItem2 item2)
            {
                return null;
            }

            TimeSpan? duration = item2.GetUInt64(Duration, out var ticks) >= 0 && ticks > 0 ? TimeSpan.FromTicks((long)ticks) : null;
            var frameRate = ReadUInt(item2, FrameRate);

            return new MediaProperties(
                duration,
                ReadString(item2, Title),
                ReadString(item2, Artist),
                ReadString(item2, Album),
                ReadUInt(item2, Year),
                ReadUInt(item2, FrameWidth),
                ReadUInt(item2, FrameHeight),
                ReadUInt(item2, Bitrate),
                frameRate is > 0 ? frameRate.Value / 1000d : null,
                ReadString(item2, Dimensions));
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            ComHelpers.Release(item);
        }
    }

    private static string? ReadString(IShellItem2 item, PropertyKey key)
    {
        if (item.GetString(key, out var pointer) < 0)
        {
            return null;
        }

        var value = NativeMethods.TakeCoTaskString(pointer);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static uint? ReadUInt(IShellItem2 item, PropertyKey key)
    {
        return item.GetUInt32(key, out var value) >= 0 && value > 0 ? value : null;
    }
}
