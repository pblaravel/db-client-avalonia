using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels;

public partial class InsertFieldViewModel : ObservableObject
{
    public required string Name { get; init; }
    public required string DataType { get; init; }
    public string Caption => Name + "  ·  " + DataType;

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _setNull;
    [ObservableProperty] private bool _useDefault;

    partial void OnUseDefaultChanged(bool value)
    {
        if (value && SetNull)
            SetNull = false;
    }

    partial void OnSetNullChanged(bool value)
    {
        if (value && UseDefault)
            UseDefault = false;
    }

    public static InsertFieldViewModel From(ColumnRef column) => new()
    {
        Name = column.Name,
        DataType = column.DataType,
        UseDefault = !string.IsNullOrWhiteSpace(column.DefaultExpression),
    };
}

public partial class InsertRowViewModel : ObservableObject
{
    public InsertRowViewModel(string relation, IReadOnlyList<ColumnRef> columns)
    {
        Relation = relation;
        foreach (var column in columns)
            Fields.Add(InsertFieldViewModel.From(column));
    }

    public string Relation { get; }
    public ObservableCollection<InsertFieldViewModel> Fields { get; } = [];

    public IReadOnlyList<InsertAssignment> Assignments()
    {
        var result = new List<InsertAssignment>();
        foreach (var field in Fields)
        {
            if (field.UseDefault)
                continue;
            result.Add(new InsertAssignment(field.Name, field.DataType, field.SetNull, field.Text));
        }

        return result;
    }
}
