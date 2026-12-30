using CommunityToolkit.Mvvm.ComponentModel;

namespace BDClientPB.ViewModels.Workspace;

public sealed partial class ResultRow(string?[] values) : ObservableObject
{
    [ObservableProperty]
    public partial string?[] Values { get; set; } = values;
}
