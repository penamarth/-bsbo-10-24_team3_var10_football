namespace FootballTickets;

// Оба хранилища работают со списками обычных объектов в памяти.
public class StadiumRepository
{
    private readonly List<Stadium> stadiums = new();

    public Stadium GetById(int stadiumId)
    {
        Console.WriteLine($"StadiumRepository.GetById({stadiumId})");
        return stadiums.FirstOrDefault(stadium => stadium.Id == stadiumId)
            ?? throw new InvalidOperationException("Стадион не найден.");
    }

    public void Save(Stadium stadium)
    {
        Console.WriteLine($"StadiumRepository.Save({stadium.Id})");
        stadiums.RemoveAll(x => x.Id == stadium.Id);
        stadiums.Add(stadium);
    }
}

public class TicketOfficeStore
{
    private readonly List<Sale> sales = new();
    private readonly List<Reservation> reservations = new();
    private readonly List<Refund> refunds = new();
    private readonly List<SubscriptionPlan> plans = new();

    public Sale FindSale(int id)
    {
        Console.WriteLine($"TicketOfficeStore.FindSale({id})");
        return sales.FirstOrDefault(sale => sale.Id == id)
            ?? throw new InvalidOperationException("Продажа не найдена.");
    }

    public Reservation FindReservation(int id)
    {
        Console.WriteLine($"TicketOfficeStore.FindReservation({id})");
        return reservations.FirstOrDefault(reservation => reservation.Id == id)
            ?? throw new InvalidOperationException("Бронь не найдена.");
    }

    public AdmissionDocument FindDocument(int id)
    {
        Console.WriteLine($"TicketOfficeStore.FindDocument({id})");
        return sales.SelectMany(sale => sale.Documents).FirstOrDefault(document => document.Id == id)
            ?? throw new InvalidOperationException("Билет или абонемент не найден.");
    }

    public Refund FindRefund(int id)
    {
        Console.WriteLine($"TicketOfficeStore.FindRefund({id})");
        return refunds.FirstOrDefault(refund => refund.Id == id)
            ?? throw new InvalidOperationException("Возврат не найден.");
    }

    public SubscriptionPlan FindPlan(int id)
    {
        Console.WriteLine($"TicketOfficeStore.FindPlan({id})");
        return plans.FirstOrDefault(plan => plan.Id == id)
            ?? throw new InvalidOperationException("Вид абонемента не найден.");
    }

    public void SaveSale(Sale sale)
    {
        Console.WriteLine($"TicketOfficeStore.SaveSale({sale.Id})");
        sales.RemoveAll(x => x.Id == sale.Id);
        sales.Add(sale);
    }

    public void SaveReservation(Reservation reservation)
    {
        Console.WriteLine($"TicketOfficeStore.SaveReservation({reservation.Id})");
        reservations.RemoveAll(x => x.Id == reservation.Id);
        reservations.Add(reservation);
    }

    public void SaveRefund(Refund refund)
    {
        Console.WriteLine($"TicketOfficeStore.SaveRefund({refund.Id})");
        refunds.RemoveAll(x => x.Id == refund.Id);
        refunds.Add(refund);
    }

    public void SavePlan(SubscriptionPlan plan)
    {
        Console.WriteLine($"TicketOfficeStore.SavePlan({plan.Id})");
        plans.RemoveAll(x => x.Id == plan.Id);
        plans.Add(plan);
    }
}
