using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

public static partial class DbErrors
{
    public static string Humanize(Exception exception, TableName? table = null, string? sql = null)
    {
        if (Find<PostgresException>(exception) is { } error)
            return Explain(error, table) is { } explanation ? explanation + "\n" + Format(error, sql) : Format(error, sql);
        if (IsPasswordMissing(exception))
            return "Сервер требует пароль.";
        if (IsTimeout(exception))
            return "Сервер не ответил вовремя.\n" + exception.Message;
        if (Find<SocketException>(exception) is not null)
            return "Сервер недоступен. Проверьте хост, порт и что PostgreSQL запущен.\n" + exception.Message;
        return exception.Message;
    }

    public static string? FindColumn(Exception exception, IReadOnlyList<ColumnValue> values)
    {
        if (Find<PostgresException>(exception) is not { } error)
            return null;
        if (!string.IsNullOrEmpty(error.ColumnName))
            return error.ColumnName;
        if (error.SqlState == PostgresErrorCodes.StringDataRightTruncation)
            return values.FirstOrDefault(value => value.Text?.Length > DataTypes.MaxLength(value.Column.DataType))?.Column.Name;

        var parameter = ParameterPattern().Match(error.Where ?? "");
        if (parameter.Success
            && int.TryParse(parameter.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= 1
            && number <= values.Count)
            return values[number - 1].Column.Name;

        var key = KeyPattern().Match(error.Detail ?? "");
        return key.Success
            ? values.FirstOrDefault(value => key.Groups[1].Value.Split(", ").Contains(value.Column.Name))?.Column.Name
            : null;
    }

    public static bool RequiresPassword(Exception exception) =>
        IsPasswordMissing(exception) || Find<PostgresException>(exception)?.SqlState == PostgresErrorCodes.InvalidPassword;

    public static bool IsTimeout(Exception exception) =>
        Find<TimeoutException>(exception) is not null || Find<PostgresException>(exception)?.SqlState == PostgresErrorCodes.QueryCanceled;

    private static bool IsPasswordMissing(Exception exception) =>
        Find<NpgsqlException>(exception)?.Message.StartsWith("No password has been provided", StringComparison.Ordinal) == true;

    private static string? Explain(PostgresException error, TableName? table) => error.SqlState switch
    {
        PostgresErrorCodes.InvalidPassword => "Неверный пароль или пользователь.",
        PostgresErrorCodes.InvalidAuthorizationSpecification => "Сервер не разрешил вход.",
        PostgresErrorCodes.InvalidCatalogName => "База не найдена.",
        PostgresErrorCodes.TooManyConnections => "Сервер не принимает новые подключения: все места заняты.",
        PostgresErrorCodes.ReadOnlySqlTransaction => "Запрос отклонён: включён режим «Только чтение». Снимите флажок, чтобы изменять данные.",
        PostgresErrorCodes.QueryCanceled => "Запрос остановлен: он выполнялся слишком долго.",
        PostgresErrorCodes.InsufficientPrivilege => "Недостаточно прав для этого действия.",
        PostgresErrorCodes.NotNullViolation => $"Заполните «{error.ColumnName}»: колонка обязательная.",
        PostgresErrorCodes.UniqueViolation => DescribeKey(error, "Такое значение уже есть"),
        PostgresErrorCodes.ForeignKeyViolation => ExplainReference(error, table),
        PostgresErrorCodes.CheckViolation => $"Значение не проходит проверку «{error.ConstraintName}».",
        PostgresErrorCodes.StringDataRightTruncation => "Текст длиннее, чем разрешает колонка.",
        PostgresErrorCodes.InvalidTextRepresentation => "Значение не подходит под тип колонки.",
        PostgresErrorCodes.InvalidDatetimeFormat or PostgresErrorCodes.DatetimeFieldOverflow => "Неверная дата или время.",
        PostgresErrorCodes.NumericValueOutOfRange => "Число не помещается в колонку.",
        PostgresErrorCodes.SyntaxError => "Ошибка в тексте запроса.",
        PostgresErrorCodes.UndefinedTable => "Такой таблицы нет.",
        PostgresErrorCodes.UndefinedColumn => "Такой колонки нет.",
        PostgresErrorCodes.UndefinedFunction => "Такой функции нет или у неё другие аргументы.",
        _ => null,
    };

    private static string ExplainReference(PostgresException error, TableName? table)
    {
        if (table is null)
            return $"Нарушена связь между таблицами «{error.ConstraintName}».";
        return error.SchemaName == table.Schema && error.TableName == table.Name
            ? DescribeKey(error, "В связанной таблице нет такой записи")
            : $"На запись ссылается таблица «{error.TableName}». Сначала измените или удалите связанные строки.";
    }

    private static string DescribeKey(PostgresException error, string text)
    {
        var key = KeyPattern().Match(error.Detail ?? "");
        return key.Success ? $"{text}: {key.Groups[1].Value} = {key.Groups[2].Value}." : text + ".";
    }

    private static string Format(PostgresException error, string? sql)
    {
        var builder = new StringBuilder(error.MessageText).Append(" [").Append(error.SqlState).Append(']');
        if (error.Position > 0 && error.Position <= sql?.Length)
        {
            var before = sql.AsSpan(0, error.Position - 1);
            builder.Append($"\nСтрока {before.Count('\n') + 1}, символ {before.Length - before.LastIndexOf('\n')}");
        }

        if (!string.IsNullOrWhiteSpace(error.Detail))
            builder.Append('\n').Append(error.Detail);
        if (!string.IsNullOrWhiteSpace(error.Hint))
            builder.Append('\n').Append(error.Hint);
        return builder.ToString();
    }

    private static T? Find<T>(Exception exception) where T : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is T found)
                return found;
        }

        return null;
    }

    [GeneratedRegex(@"\$(\d+)")]
    private static partial Regex ParameterPattern();

    [GeneratedRegex(@"\((.+?)\)=\((.*)\)", RegexOptions.Singleline)]
    private static partial Regex KeyPattern();
}
