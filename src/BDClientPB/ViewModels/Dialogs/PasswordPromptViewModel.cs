using CommunityToolkit.Mvvm.ComponentModel;
using BDClientPB.Services;

namespace BDClientPB.ViewModels.Dialogs;

public sealed partial class PasswordPromptViewModel(string connectionName, string? problem, bool remember) : ObservableObject
{
    public string Title { get; } = $"Пароль для «{connectionName}»";
    public string? Problem { get; } = problem;

    [ObservableProperty]
    public partial string? Password { get; set; }

    [ObservableProperty]
    public partial bool IsRemembered { get; set; } = remember;

    public PasswordAnswer Answer => new(Password ?? "", IsRemembered);
}
