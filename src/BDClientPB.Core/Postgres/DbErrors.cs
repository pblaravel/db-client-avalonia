using Npgsql;

namespace BDClientPB.Core.Postgres;

public static class DbErrors
{
    public static string Format(Exception exception)
    {
        if (exception is PostgresException postgres)
        {
            var builder = new System.Text.StringBuilder(postgres.MessageText);
            if (!string.IsNullOrWhiteSpace(postgres.Detail))
                builder.Append('\n').Append(postgres.Detail);
            if (!string.IsNullOrWhiteSpace(postgres.Hint))
                builder.Append('\n').Append(postgres.Hint);
            return builder.ToString();
        }

        return exception.Message;
    }

    public static string Humanize(Exception exception)
    {
        var raw = Format(exception);
        if (IsAuthFailure(exception) || raw.Contains("password authentication failed", StringComparison.OrdinalIgnoreCase))
            return "Неверный пароль или пользователь.\n" + raw;
        if (raw.Contains("Failed to connect", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("Connection refused", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("No such host", StringComparison.OrdinalIgnoreCase))
            return "Сервер недоступен. Проверьте хост, порт и что PostgreSQL запущен.\n" + raw;
        if (raw.Contains("database", StringComparison.OrdinalIgnoreCase)
            && raw.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            return "База не найдена.\n" + raw;
        return raw;
    }

    public static bool IsAuthFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres && postgres.SqlState == "28P01")
                return true;
        }

        return false;
    }

    public static bool IsTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException)
                return true;
        }

        return exception.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase);
    }
}
