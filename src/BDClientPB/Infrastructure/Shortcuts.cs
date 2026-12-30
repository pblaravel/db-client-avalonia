using Avalonia.Input;

namespace BDClientPB.Infrastructure;

public static class Shortcuts
{
    private static readonly KeyModifiers Command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
    private static readonly string CommandText = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    public static KeyGesture NewConnection { get; } = new(Key.N, Command);
    public static KeyGesture NewQuery { get; } = new(Key.T, Command);
    public static KeyGesture CloseTab { get; } = new(Key.W, Command);
    public static KeyGesture Search { get; } = new(Key.F, Command);
    public static KeyGesture Refresh { get; } = new(Key.F5);
    public static KeyGesture RefreshAlternative { get; } = new(Key.R, Command);
    public static KeyGesture Run { get; } = new(Key.Enter, Command);
    public static KeyGesture Save { get; } = new(Key.S, Command);
    public static KeyGesture Copy { get; } = new(Key.C, Command);

    public static string NewConnectionTip { get; } = Tip("Новое подключение", NewConnection);
    public static string NewQueryTip { get; } = Tip("Новый SQL-запрос", NewQuery);
    public static string CloseTabTip { get; } = Tip("Закрыть вкладку", CloseTab);
    public static string RefreshTip { get; } = Tip("Обновить", Refresh);
    public static string RunTip { get; } = Tip("Выполнить запрос или выделенную часть", Run);
    public static string SaveTip { get; } = Tip("Сохранить", Save);
    public static string SearchHint { get; } = $"Поиск по всем колонкам  {Text(Search)}";

    public static string Text(KeyGesture gesture)
    {
        var key = gesture.Key == Key.Enter ? "Enter" : gesture.Key.ToString();
        return gesture.KeyModifiers == Command ? CommandText + key : key;
    }

    private static string Tip(string text, KeyGesture gesture) => $"{text} ({Text(gesture)})";
}
