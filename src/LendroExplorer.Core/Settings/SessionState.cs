namespace LendroExplorer.Core.Settings;

public sealed class SessionState
{
    public List<string> Tabs { get; set; } = [];

    public int SelectedIndex { get; set; }

    public double? Left { get; set; }

    public double? Top { get; set; }

    public double Width { get; set; } = 1280;

    public double Height { get; set; } = 780;

    public bool Maximized { get; set; }

    public double SidebarWidth { get; set; } = 248;

    public double PreviewWidth { get; set; } = 320;
}
