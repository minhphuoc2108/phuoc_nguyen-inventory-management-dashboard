namespace InventoryDashboard.Domain.Inventory;

public static class InventoryAgeCalculator
{
    public static int? GetAgeInDays(DateOnly? arrivalDate, DateOnly dealershipLocalToday)
    {
        if (arrivalDate is null || arrivalDate > dealershipLocalToday)
        {
            return null;
        }

        return dealershipLocalToday.DayNumber - arrivalDate.Value.DayNumber;
    }

    public static bool IsAging(DateOnly? arrivalDate, bool isActive, DateOnly dealershipLocalToday) =>
        isActive && GetAgeInDays(arrivalDate, dealershipLocalToday) is > 90;
}
