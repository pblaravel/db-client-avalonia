using CommunityToolkit.Mvvm.Input;

namespace BDClientPB.ViewModels;

public sealed class CellPreview
{
    public required string Name { get; init; }
    public required string Value { get; init; }
    public required bool IsNull { get; init; }
    public required IRelayCommand CopyCommand { get; init; }
}

public sealed record StructureRow(string Name, string DataType, string Nullability, string Key, string DefaultValue);
