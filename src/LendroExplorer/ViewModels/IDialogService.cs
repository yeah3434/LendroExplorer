namespace LendroExplorer.ViewModels;

public enum DialogTone
{
    Normal,
    Danger
}

public sealed record DialogRequest(string Title, string Message, string? Detail, string PrimaryText, DialogTone Tone, string? CheckboxText = null);

public sealed record DialogResult(bool Accepted, bool Checked);

public interface IDialogService
{
    DialogResult Show(nint owner, DialogRequest request);

    void ShowError(nint owner, string message);
}
