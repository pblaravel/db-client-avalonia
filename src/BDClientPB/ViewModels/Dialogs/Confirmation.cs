namespace BDClientPB.ViewModels.Dialogs;

public sealed record Confirmation(string Title, string Message, string ConfirmText, bool IsDanger);
