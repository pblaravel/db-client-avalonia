namespace BDClientPB.Core.Postgres;

public sealed class RowConflictException(int affected) : Exception(Describe(affected))
{
    private static string Describe(int affected) => affected == 0
        ? "Строка не изменена: её уже удалили или поменяли её ключ. Обновите таблицу."
        : $"Изменения отменены: сервер затронул строк больше, чем выбрано ({affected}).";
}
