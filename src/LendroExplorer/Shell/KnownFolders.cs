using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public static class KnownFolders
{
    public static readonly Guid Desktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    public static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    public static readonly Guid Documents = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
    public static readonly Guid Pictures = new("33E28130-4E1E-4676-835A-98395C3BC3BB");
    public static readonly Guid Music = new("4BD8D571-6D19-48D3-BE97-422220080E43");
    public static readonly Guid Videos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
    public static readonly Guid Profile = new("5E6C858F-0E22-4760-9AFE-EA3317B67173");
    public static readonly Guid Programs = new("A77F5D77-2E2B-44C3-A6A2-ABA601054A51");
    public static readonly Guid Recent = new("AE50C081-EBD2-438A-8655-8A092E34987A");
    public static readonly Guid Network = new("D20BEEC4-5CA8-4905-AE3B-BF251EA09B53");
    public static readonly Guid RecycleBin = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    public static readonly Guid Computer = new("0AC0837C-BBF8-452A-850D-79D08E667CA7");
    public static readonly Guid LocalAppData = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    public static readonly Guid RoamingAppData = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");
    public static readonly Guid UserProgramFiles = new("5CD7AEE2-2219-4A67-B85D-6C9CE15660CB");
    public static readonly Guid OneDrive = new("A52BBA46-E9E1-435F-B3D9-28DAA648C0F6");

    private const uint DontVerify = 0x4000;

    public static string? GetPath(Guid folderId)
    {
        var hresult = NativeMethods.SHGetKnownFolderPath(folderId, DontVerify, 0, out var pointer);
        var path = NativeMethods.TakeCoTaskString(pointer);
        return hresult >= 0 && !string.IsNullOrWhiteSpace(path) ? path : null;
    }

    public static IReadOnlyList<Guid> QuickAccessFolders { get; } = [Desktop, Downloads, Documents, Pictures, Music, Videos];
}
