namespace FootballTickets;

public enum AllocationOwner { Sale, Reservation, Ticket, Subscription }

public class Seat
{
    public int Id { get; }
    public string Sector { get; }
    public int Row { get; }
    public int Number { get; }
    public decimal Price { get; }

    public Seat(int id, string sector, int row, int number, decimal price)
    {
        Console.WriteLine($"Seat: создано место {id}, сектор {sector}, ряд {row}, номер {number}");
        Id = id;
        Sector = sector;
        Row = row;
        Number = number;
        Price = price;
    }
}

public class SeatAllocation
{
    public int MatchId { get; }
    public int SeatId { get; }
    public AllocationOwner OwnerType { get; internal set; }
    public int OwnerId { get; internal set; }
    public DateTime? ExpiresAt { get; internal set; }
    public int? PaymentId { get; internal set; }

    public SeatAllocation(int matchId, int seatId, AllocationOwner ownerType, int ownerId, DateTime? expiresAt)
    {
        Console.WriteLine($"SeatAllocation: матч {matchId}, место {seatId}, {ownerType} #{ownerId}");
        MatchId = matchId;
        SeatId = seatId;
        OwnerType = ownerType;
        OwnerId = ownerId;
        ExpiresAt = expiresAt;
    }
}

// Прототип: копируется конфигурация, а не физический стадион или занятость мест.
public interface ILayoutPrototype
{
    StadiumLayout Clone();
}

public class StadiumLayout : ILayoutPrototype
{
    private readonly Dictionary<string, List<int>> sectors;
    private readonly Dictionary<int, List<int>> neighbours;
    private readonly HashSet<string> closedSectors = new();
    private bool isFrozen;

    public StadiumLayout(Dictionary<string, List<int>> sectors, Dictionary<int, List<int>> neighbours)
    {
        Console.WriteLine("StadiumLayout: создана схема");
        this.sectors = sectors.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value));
        this.neighbours = neighbours.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value));
    }

    public StadiumLayout Clone()
    {
        Console.WriteLine("StadiumLayout.Clone() — Прототип");
        var copy = new StadiumLayout(sectors, neighbours);
        copy.closedSectors.UnionWith(closedSectors);
        // Копия является черновиком следующего матча, её можно настроить до публикации. (не копируем frozen)
        return copy;
    }

    public bool IsSeatOpen(int seatId)
    {
        Console.WriteLine($"StadiumLayout.IsSeatOpen({seatId})");
        return sectors.Any(pair => pair.Value.Contains(seatId) && !closedSectors.Contains(pair.Key));
    }

    public bool AreAdjacent(int firstId, int secondId) //являются ли два места соседними
    {
        Console.WriteLine($"StadiumLayout.AreAdjacent({firstId}, {secondId})");
        return neighbours.TryGetValue(firstId, out var adjacent) && adjacent.Contains(secondId);
    }

    public void CloseSector(string sector)
    {
        Console.WriteLine($"StadiumLayout.CloseSector({sector})");
        if (isFrozen || !sectors.ContainsKey(sector))
            throw new InvalidOperationException("Схема зафиксирована или сектор не существует.");
        closedSectors.Add(sector);
    }

    public void Freeze()
    {
        Console.WriteLine("StadiumLayout.Freeze()");
        isFrozen = true;
    }
}

public class Match
{
    public int Id { get; }
    public DateTime StartAt { get; }
    public StadiumLayout Layout { get; }
    public bool IsPublished { get; private set; }

    public Match(int id, DateTime startAt, StadiumLayout layout)
    {
        Console.WriteLine($"Match: создан матч {id}");
        Id = id;
        StartAt = startAt;
        Layout = layout;
    }

    public bool HasStarted(DateTime now)
    {
        Console.WriteLine($"Match.HasStarted() — матч {Id}");
        return now >= StartAt;
    }

    public bool CanSelectSeats(DateTime now)
    {
        Console.WriteLine($"Match.CanSelectSeats() — матч {Id}");
        return IsPublished && !HasStarted(now) && StartAt - now > TimeSpan.FromMinutes(15);
    }

    public bool CanReserve(DateTime now)
    {
        Console.WriteLine($"Match.CanReserve() — матч {Id}");
        return IsPublished && StartAt - now >= TimeSpan.FromHours(25);
    }

    public void CloseSector(string sector)
    {
        Console.WriteLine($"Match.CloseSector({sector})");
        Layout.CloseSector(sector);
    }

    public void Publish()
    {
        Console.WriteLine($"Match.Publish() — матч {Id}");
        Layout.Freeze();
        IsPublished = true;
    }
}

// Корень агрегата: только стадион изменяет действующие закрепления мест.
public class Stadium
{
    public int Id { get; }
    public string Name { get; }
    public StadiumLayout LayoutTemplate { get; }
    private readonly List<Seat> seats;
    private readonly List<Match> matches = new();
    private readonly List<SeatAllocation> allocations = new();

    // Внутренняя память о выкупе нужна, чтобы восстановить исходную бронь при истечении удержания.
    private readonly Dictionary<int, Reservation> buyouts = new();

    public Stadium(int id, string name, List<Seat> seats, StadiumLayout layoutTemplate)
    {
        Console.WriteLine($"Stadium: создан стадион «{name}»");
        Id = id;
        Name = name;
        this.seats = new List<Seat>(seats);
        LayoutTemplate = layoutTemplate;
    }

    public Match GetMatch(int matchId)
    {
        Console.WriteLine($"Stadium.GetMatch({matchId})");
        var result = matches.FirstOrDefault(match => match.Id == matchId);

        if (result == null)
        {
            throw new InvalidOperationException("Матч не найден.");
        }

        return result;
    }

    public Seat GetSeat(int seatId)
    {
        Console.WriteLine($"Stadium.GetSeat({seatId})");
        return seats.FirstOrDefault(seat => seat.Id == seatId)
            ?? throw new InvalidOperationException("Место не найдено.");
    }

    public Match CreateMatch(int matchId, DateTime startAt)
    {
        Console.WriteLine($"Stadium.CreateMatch({matchId})");
        if (matches.Any(match => match.Id == matchId))
            throw new InvalidOperationException("Матч уже существует.");
        ILayoutPrototype prototype = LayoutTemplate;
        var match = new Match(matchId, startAt, prototype.Clone());
        matches.Add(match);
        return match;
    }

    public List<Seat> GetFreeSeats(int matchId, DateTime now)
    {
        Console.WriteLine($"Stadium.GetFreeSeats({matchId})");
        ExpireAllocations(now);
        var match = GetMatch(matchId);
        if (!match.IsPublished || match.HasStarted(now)) return new List<Seat>();
        return seats.Where(seat => match.Layout.IsSeatOpen(seat.Id) &&
            !allocations.Any(a => a.MatchId == matchId && a.SeatId == seat.Id)).ToList();
    }

    public bool TryHold(List<int> matchIds, List<int> seatIds, int saleId, DateTime until)
    {
        Console.WriteLine($"Stadium.TryHold() — продажа {saleId}, места {string.Join(", ", seatIds)}");
        var now = DateTime.Now;
        ExpireAllocations(now);
        if (until <= now || matchIds.Count == 0 || matchIds.Distinct().Count() != matchIds.Count ||
            seatIds.Count == 0 || seatIds.Distinct().Count() != seatIds.Count ||
            allocations.Any(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId && a.PaymentId.HasValue))
            return false;

        // Сначала проверяем ВСЕ пары. Старый набор при отказе сохраняется.
        foreach (int matchId in matchIds)
        {
            var match = GetMatch(matchId);
            if (!match.CanSelectSeats(now)) return false;
            foreach (int seatId in seatIds)
            {
                if (!seats.Any(seat => seat.Id == seatId) || !match.Layout.IsSeatOpen(seatId))
                    return false;
                if (allocations.Any(a => a.MatchId == matchId && a.SeatId == seatId &&
                    (a.OwnerType != AllocationOwner.Sale || a.OwnerId != saleId))) return false;
            }
        }

        // После успешной общей проверки заменяем набор одной операцией.
        allocations.RemoveAll(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId);
        foreach (int matchId in matchIds)
            foreach (int seatId in seatIds)
                allocations.Add(new SeatAllocation(matchId, seatId, AllocationOwner.Sale, saleId, until));
        return true;
    }

    public bool TryReserve(int matchId, List<int> seatIds, int reservationId, DateTime until)
    {
        Console.WriteLine($"Stadium.TryReserve() — бронь {reservationId}");
        var now = DateTime.Now;
        ExpireAllocations(now);
        var match = GetMatch(matchId);
        if (!match.CanReserve(now) || until <= now || seatIds.Count == 0 ||
            seatIds.Distinct().Count() != seatIds.Count) return false;
        foreach (int seatId in seatIds)
        {
            if (!seats.Any(seat => seat.Id == seatId) || !match.Layout.IsSeatOpen(seatId) ||
                allocations.Any(a => a.MatchId == matchId && a.SeatId == seatId)) return false;
        }
        foreach (int seatId in seatIds)
            allocations.Add(new SeatAllocation(matchId, seatId, AllocationOwner.Reservation, reservationId, until));
        return true;
    }

    public bool BeginBuyout(Reservation reservation, int saleId, DateTime until)
    {
        Console.WriteLine($"Stadium.BeginBuyout() — бронь {reservation.Id}, продажа {saleId}");
        var now = DateTime.Now;
        ExpireAllocations(now);
        if (!reservation.IsActive(now) || until <= now) return false;
        var held = allocations.Where(a => a.OwnerType == AllocationOwner.Reservation &&
            a.OwnerId == reservation.Id).ToList();
        if (held.Count != reservation.SeatIds.Count || reservation.SeatIds.Any(seatId =>
            !held.Any(a => a.MatchId == reservation.MatchId && a.SeatId == seatId))) return false;

        // Меняем владельца без промежуточного освобождения.
        foreach (var a in held)
        {
            a.OwnerType = AllocationOwner.Sale;
            a.OwnerId = saleId;
            a.ExpiresAt = until;
        }
        buyouts[saleId] = reservation;
        return true;
    }

    public void RestoreReservation(Reservation reservation, int saleId, DateTime now)
    {
        Console.WriteLine($"Stadium.RestoreReservation() — бронь {reservation.Id}");
        if (!buyouts.TryGetValue(saleId, out var original) || original.Id != reservation.Id) return;
        var held = allocations.Where(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId).ToList();
        if (held.Any(a => a.PaymentId.HasValue))
            throw new InvalidOperationException("Нельзя восстановить бронь при неизвестном результате оплаты.");
        if (now < reservation.ExpiresAt)
        {
            foreach (var a in held)
            {
                a.OwnerType = AllocationOwner.Reservation;
                a.OwnerId = reservation.Id;
                a.ExpiresAt = reservation.ExpiresAt;
            }
        }
        else
        {
            allocations.RemoveAll(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId);
        }
        buyouts.Remove(saleId);
    }

    public void ProtectHolds(int saleId, int paymentId)
    {
        Console.WriteLine($"Stadium.ProtectHolds({saleId}, {paymentId})");
        var held = allocations.Where(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId).ToList();
        if (held.Count == 0 || held.Any(a => a.ExpiresAt <= DateTime.Now || a.PaymentId.HasValue))
            throw new InvalidOperationException("Удержания отсутствуют, истекли или защищены другой оплатой.");
        foreach (var a in held) a.PaymentId = paymentId;
    }

    public void UnprotectHolds(int saleId, int paymentId)
    {
        Console.WriteLine($"Stadium.UnprotectHolds({saleId}, {paymentId})");
        foreach (var a in allocations.Where(a => a.OwnerType == AllocationOwner.Sale &&
                     a.OwnerId == saleId && a.PaymentId == paymentId)) a.PaymentId = null;
    }

    public void ConfirmSale(int saleId, List<AdmissionDocument> documents)
    {
        Console.WriteLine($"Stadium.ConfirmSale({saleId})");
        // Сопоставляем каждое выданное право с конкретным удержанием.
        var rights = new List<(int MatchId, int SeatId, AllocationOwner Owner, int Id)>();
        foreach (var document in documents)
        {
            if (document.SaleId != saleId) throw new InvalidOperationException("Чужой документ.");
            if (document is Ticket ticket)
                rights.Add((ticket.MatchId, ticket.SeatId, AllocationOwner.Ticket, ticket.Id));
            else if (document is Subscription subscription)
                foreach (int matchId in subscription.MatchIds)
                    rights.Add((matchId, subscription.SeatId, AllocationOwner.Subscription, subscription.Id));
        }

        var held = allocations.Where(a => a.OwnerType == AllocationOwner.Sale && a.OwnerId == saleId).ToList();
        if (rights.Count == 0 || rights.Count != held.Count ||
            rights.Select(r => (r.MatchId, r.SeatId)).Distinct().Count() != rights.Count ||
            rights.Any(r => !held.Any(a => a.MatchId == r.MatchId && a.SeatId == r.SeatId && a.PaymentId.HasValue)))
            throw new InvalidOperationException("Документы не соответствуют защищённым удержаниям.");

        foreach (var right in rights)
        {
            var a = held.Single(a => a.MatchId == right.MatchId && a.SeatId == right.SeatId);
            a.OwnerType = right.Owner;
            a.OwnerId = right.Id;
            a.ExpiresAt = null;
            a.PaymentId = null;
        }
        buyouts.Remove(saleId);
    }

    public void Release(AllocationOwner ownerType, int ownerId)
    {
        Console.WriteLine($"Stadium.Release({ownerType}, {ownerId})");
        allocations.RemoveAll(a => a.OwnerType == ownerType && a.OwnerId == ownerId && !a.PaymentId.HasValue);
    }

    public void ExpireAllocations(DateTime now)
    {
        Console.WriteLine("Stadium.ExpireAllocations()");
        // время проверяется при обращениях, без фонового таймера.
        var expiredBuyouts = buyouts.Where(pair => allocations.Any(a =>
            a.OwnerType == AllocationOwner.Sale && a.OwnerId == pair.Key && !a.PaymentId.HasValue &&
            a.ExpiresAt <= now)).ToList();
        foreach (var pair in expiredBuyouts)
        {
            RestoreReservation(pair.Value, pair.Key, now);
            pair.Value.Restore(now);
        }
        allocations.RemoveAll(a => !a.PaymentId.HasValue && a.ExpiresAt.HasValue && a.ExpiresAt.Value <= now);
    }
}
