namespace FootballTickets;

public enum SeatSelectionMode { SameRow, SameSector }

public class GroupRequest
{
    public int Count { get; }
    public string? PreferredSector { get; }
    public decimal? MaxTotalPrice { get; }
    public SeatSelectionMode Mode { get; }

    public GroupRequest(int count, string? preferredSector, decimal? maxTotalPrice, SeatSelectionMode mode)
    {
        Console.WriteLine($"GroupRequest: {count} мест, режим {mode}, бюджет {maxTotalPrice}");
        Count = count;
        PreferredSector = preferredSector;
        MaxTotalPrice = maxTotalPrice;
        Mode = mode;
    }
}

public interface ISeatSelectionStrategy
{
    List<Seat>? Select(List<Seat> seats, StadiumLayout layout, GroupRequest request);
}

public class GroupSeatSelector
{
    private ISeatSelectionStrategy strategy;

    public GroupSeatSelector(ISeatSelectionStrategy strategy)
    {
        Console.WriteLine("GroupSeatSelector: создан подборщик");
        this.strategy = strategy;
    }

    public void SetStrategy(ISeatSelectionStrategy strategy)
    {
        Console.WriteLine($"GroupSeatSelector.SetStrategy({strategy.GetType().Name})");
        this.strategy = strategy;
    }

    public List<Seat>? Suggest(List<Seat> seats, StadiumLayout layout, GroupRequest request)
    {
        Console.WriteLine("GroupSeatSelector.Suggest()");
        return strategy.Select(seats, layout, request);
    }
}

// Стратегия 1: непрерывная группа одного ряда, без прохода между местами.
public class SameRowStrategy : ISeatSelectionStrategy
{
    public List<Seat>? Select(List<Seat> seats, StadiumLayout layout, GroupRequest request)
    {
        Console.WriteLine("SameRowStrategy.Select() — места рядом в одном ряду");
        if (request.Count <= 0) return null;
        var rows = seats.Where(seat => layout.IsSeatOpen(seat.Id) &&
            (request.PreferredSector == null || seat.Sector == request.PreferredSector))
            .OrderBy(seat => seat.Sector).ThenBy(seat => seat.Row).ThenBy(seat => seat.Number)
            .GroupBy(seat => (seat.Sector, seat.Row));

        foreach (var row in rows)
        {
            var sorted = row.ToList();
            for (int start = 0; start + request.Count <= sorted.Count; start++)
            {
                var group = sorted.Skip(start).Take(request.Count).ToList();
                bool adjacent = true;
                for (int i = 1; i < group.Count; i++)
                    if (!layout.AreAdjacent(group[i - 1].Id, group[i].Id)) { adjacent = false; break; }
                if (adjacent && (!request.MaxTotalPrice.HasValue ||
                    group.Sum(seat => seat.Price) <= request.MaxTotalPrice.Value)) return group;
            }
        }
        return null;
    }
}

// Стратегия 2: любые подходящие по бюджету места одного сектора.
public class SameSectorStrategy : ISeatSelectionStrategy
{
    public List<Seat>? Select(List<Seat> seats, StadiumLayout layout, GroupRequest request)
    {
        Console.WriteLine("SameSectorStrategy.Select() — места одного сектора");
        if (request.Count <= 0) return null;
        var sectors = seats.Where(seat => layout.IsSeatOpen(seat.Id) &&
            (request.PreferredSector == null || seat.Sector == request.PreferredSector))
            .OrderBy(seat => seat.Sector).GroupBy(seat => seat.Sector);
        foreach (var sector in sectors)
        {
            // Самые дешёвые места сектора позволяют проверить ограничение бюджета.
            var group = sector.OrderBy(seat => seat.Price).ThenBy(seat => seat.Row)
                .ThenBy(seat => seat.Number).Take(request.Count).ToList();
            if (group.Count == request.Count && (!request.MaxTotalPrice.HasValue ||
                group.Sum(seat => seat.Price) <= request.MaxTotalPrice.Value)) return group;
        }
        return null;
    }
}
