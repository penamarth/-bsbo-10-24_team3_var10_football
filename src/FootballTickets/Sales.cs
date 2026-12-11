using FootballTickets.PaymentProcessing;

namespace FootballTickets;

public enum SaleStatus { Selecting, Held, PaymentPending, Completed, Cancelled }
public enum DocumentStatus { Active, Refunded }
public enum ReservationStatus { Active, InBuyout, Redeemed, Cancelled, Expired }
public enum RefundStatus { Draft, PaymentPending, Completed, Cancelled }

public class SaleItem
{
    public int MatchId { get; }
    public int SeatId { get; }
    public decimal QuotedPrice { get; }

    public SaleItem(int matchId, int seatId, decimal quotedPrice)
    {
        Console.WriteLine($"SaleItem: матч {matchId}, место {seatId}, цена {quotedPrice}");
        MatchId = matchId;
        SeatId = seatId;
        QuotedPrice = quotedPrice;
    }
}

public class Sale
{
    public int Id { get; }
    private readonly List<SaleItem> items = new();
    private readonly List<Payment> payments = new();
    private readonly List<AdmissionDocument> documents = new();
    public IReadOnlyList<SaleItem> Items => items.AsReadOnly();
    public IReadOnlyList<Payment> Payments => payments.AsReadOnly();
    public IReadOnlyList<AdmissionDocument> Documents => documents.AsReadOnly();
    public DateTime CreatedAt { get; }
    public List<int> MatchIds { get; }
    public int? PlanId { get; }
    public int? ReservationId { get; }
    public SaleStatus Status { get; private set; } = SaleStatus.Selecting;
    public decimal Total => items.Sum(item => item.QuotedPrice);
    public DateTime? HoldExpiresAt { get; private set; }

    public Sale(int id, List<int> matchIds, DateTime createdAt, int? planId = null, int? reservationId = null)
    {
        Console.WriteLine($"Sale: создана продажа {id}");
        Id = id;
        MatchIds = new List<int>(matchIds);
        CreatedAt = createdAt;
        PlanId = planId;
        ReservationId = reservationId;
    }

    public void SetSelection(List<SaleItem> items, DateTime until)
    {
        Console.WriteLine($"Sale.SetSelection() — продажа {Id}");
        if (Status is not (SaleStatus.Selecting or SaleStatus.Held) || items.Count == 0)
            throw new InvalidOperationException("Выбор мест невозможен.");
        this.items.Clear();
        this.items.AddRange(items);
        HoldExpiresAt ??= until; // Замена мест не меняет первоначального срока.
        Status = SaleStatus.Held;
    }

    public void BeginPayment(Payment payment)
    {
        Console.WriteLine($"Sale.BeginPayment({payment.Id})");
        if (Status != SaleStatus.Held || items.Count == 0 || payment.Kind != PaymentKind.Charge || payment.Amount != Total)
            throw new InvalidOperationException("Продажа не готова к оплате.");
        payments.Add(payment);
        Status = SaleStatus.PaymentPending;
    }

    public void Complete(List<AdmissionDocument> documents)
    {
        Console.WriteLine($"Sale.Complete() — продажа {Id}");
        if (Status == SaleStatus.Completed) return;
        if (Status != SaleStatus.PaymentPending || payments.LastOrDefault()?.Status != PaymentStatus.Succeeded ||
            documents.Count == 0)
            throw new InvalidOperationException("Продажа не оплачена.");
        this.documents.AddRange(documents);
        Status = SaleStatus.Completed;
    }

    public void PaymentDeclined()
    {
        Console.WriteLine("Sale.PaymentDeclined()");
        if (Status != SaleStatus.PaymentPending || payments.LastOrDefault()?.Status != PaymentStatus.Declined)
            throw new InvalidOperationException("Отказ оплаты не подтверждён.");
        Status = SaleStatus.Held;
    }

    public void Cancel()
    {
        Console.WriteLine($"Sale.Cancel() — продажа {Id}");
        if (Status is SaleStatus.PaymentPending or SaleStatus.Completed)
            throw new InvalidOperationException("Продажу нельзя отменить.");
        Status = SaleStatus.Cancelled;
    }
}

public abstract class AdmissionDocument
{
    public int Id { get; }
    public int SaleId { get; }
    public decimal PaidPrice { get; }
    public DocumentStatus Status { get; private set; } = DocumentStatus.Active;
    public int? RefundLockId { get; private set; }

    protected AdmissionDocument(int id, int saleId, decimal paidPrice)
    {
        Console.WriteLine($"AdmissionDocument: документ {id}, стоимость {paidPrice}");
        Id = id;
        SaleId = saleId;
        PaidPrice = paidPrice;
    }

    public bool CanRefund(DateTime firstMatchStart, DateTime now)
    {
        Console.WriteLine($"{GetType().Name}.CanRefund() [AdmissionDocument] — документ {Id}");
        return Status == DocumentStatus.Active && !RefundLockId.HasValue && now < firstMatchStart;
    }

    public bool TryLockRefund(int refundId)
    {
        Console.WriteLine($"{GetType().Name}.TryLockRefund({refundId}) [AdmissionDocument]");
        if (Status != DocumentStatus.Active || RefundLockId.HasValue) return false;
        RefundLockId = refundId;
        return true;
    }

    public void UnlockRefund(int refundId)
    {
        Console.WriteLine($"{GetType().Name}.UnlockRefund({refundId}) [AdmissionDocument]");
        if (RefundLockId == refundId) RefundLockId = null;
    }

    public void Invalidate(int refundId)
    {
        Console.WriteLine($"{GetType().Name}.Invalidate({refundId}) [AdmissionDocument]");
        if (RefundLockId != refundId || Status != DocumentStatus.Active)
            throw new InvalidOperationException("Документ не заблокирован этим возвратом.");
        Status = DocumentStatus.Refunded;
        RefundLockId = null;
    }
}

public class Ticket : AdmissionDocument
{
    public int MatchId { get; }
    public int SeatId { get; }

    public Ticket(int id, int saleId, decimal paidPrice, int matchId, int seatId)
        : base(id, saleId, paidPrice)
    {
        Console.WriteLine($"Ticket: выпущен билет {id}, матч {matchId}, место {seatId}");
        MatchId = matchId;
        SeatId = seatId;
    }
}

public class Subscription : AdmissionDocument
{
    public int PlanId { get; }
    public int SeatId { get; }
    public List<int> MatchIds { get; }

    public Subscription(int id, int saleId, decimal paidPrice, int planId, int seatId, List<int> matchIds)
        : base(id, saleId, paidPrice)
    {
        Console.WriteLine($"Subscription: выпущен абонемент {id}, место {seatId}, матчи {string.Join(", ", matchIds)}");
        PlanId = planId;
        SeatId = seatId;
        MatchIds = new List<int>(matchIds);
    }
}

public class SubscriptionPlan
{
    public int Id { get; }
    public string Name { get; }
    public List<int> MatchIds { get; }

    public SubscriptionPlan(int id, string name, List<int> matchIds)
    {
        Console.WriteLine($"SubscriptionPlan: {name}");
        if (matchIds.Count == 0 || matchIds.Distinct().Count() != matchIds.Count)
            throw new InvalidOperationException("Нужен непустой набор разных матчей.");
        Id = id;
        Name = name;
        MatchIds = new List<int>(matchIds);
    }
}

public class Reservation
{
    public int Id { get; }
    public int MatchId { get; }
    public List<int> SeatIds { get; }
    public DateTime ExpiresAt { get; }
    public ReservationStatus Status { get; private set; } = ReservationStatus.Active;
    private int? buyoutSaleId;

    public Reservation(int id, int matchId, List<int> seatIds, DateTime expiresAt)
    {
        Console.WriteLine($"Reservation: создана бронь {id}");
        Id = id;
        MatchId = matchId;
        SeatIds = new List<int>(seatIds);
        ExpiresAt = expiresAt;
    }

    public bool IsActive(DateTime now)
    {
        Console.WriteLine($"Reservation.IsActive() — бронь {Id}");
        if (Status == ReservationStatus.Active && now >= ExpiresAt) Status = ReservationStatus.Expired;
        return Status == ReservationStatus.Active;
    }

    public void BeginBuyout(int saleId)
    {
        Console.WriteLine($"Reservation.BeginBuyout({saleId})");
        if (Status != ReservationStatus.Active)
            throw new InvalidOperationException("Бронь недействительна.");
        buyoutSaleId = saleId;
        Status = ReservationStatus.InBuyout;
    }

    public void Restore(DateTime now)
    {
        Console.WriteLine($"Reservation.Restore() — бронь {Id}");
        if (Status != ReservationStatus.InBuyout) return;
        buyoutSaleId = null;
        Status = now < ExpiresAt ? ReservationStatus.Active : ReservationStatus.Expired;
    }

    public void MarkRedeemed()
    {
        Console.WriteLine("Reservation.MarkRedeemed()");
        if (Status != ReservationStatus.InBuyout)
            throw new InvalidOperationException("Бронь не находится в выкупе.");
        buyoutSaleId = null;
        Status = ReservationStatus.Redeemed;
    }

    public void Cancel()
    {
        Console.WriteLine($"Reservation.Cancel() — бронь {Id}");
        if (Status != ReservationStatus.Active)
            throw new InvalidOperationException("Бронь нельзя отменить.");
        Status = ReservationStatus.Cancelled;
    }

    // Внутренняя проверка: отмена старой продажи не должна затрагивать новый выкуп.
    internal bool IsBuyoutOf(int saleId) => buyoutSaleId == saleId && Status == ReservationStatus.InBuyout;
}

public class Refund
{
    public int Id { get; }
    public List<int> DocumentIds { get; }
    public decimal Total { get; }
    public RefundStatus Status { get; private set; } = RefundStatus.Draft;
    private readonly List<Payment> payments = new();
    public IReadOnlyList<Payment> Payments => payments.AsReadOnly();

    public Refund(int id, List<int> documentIds, decimal total)
    {
        Console.WriteLine($"Refund: создан возврат {id}, сумма {total}");
        Id = id;
        DocumentIds = new List<int>(documentIds);
        Total = total;
    }

    public void BeginPayout(Payment payment)
    {
        Console.WriteLine($"Refund.BeginPayout({payment.Id})");
        if (Status != RefundStatus.Draft || payment.Kind != PaymentKind.Payout || payment.Amount != Total)
            throw new InvalidOperationException("Возврат не готов к выплате.");
        payments.Add(payment);
        Status = RefundStatus.PaymentPending;
    }

    public void Complete()
    {
        Console.WriteLine($"Refund.Complete() — возврат {Id}");
        if (Status == RefundStatus.Completed) return;
        if (Status != RefundStatus.PaymentPending || payments.LastOrDefault()?.Status != PaymentStatus.Succeeded)
            throw new InvalidOperationException("Выплата не подтверждена.");
        Status = RefundStatus.Completed;
    }

    public void PayoutDeclined()
    {
        Console.WriteLine("Refund.PayoutDeclined()");
        if (Status != RefundStatus.PaymentPending || payments.LastOrDefault()?.Status != PaymentStatus.Declined)
            throw new InvalidOperationException("Отказ выплаты не подтверждён.");
        Status = RefundStatus.Draft;
    }

    public void Cancel()
    {
        Console.WriteLine($"Refund.Cancel() — возврат {Id}");
        if (Status is RefundStatus.PaymentPending or RefundStatus.Completed)
            throw new InvalidOperationException("Возврат нельзя отменить.");
        Status = RefundStatus.Cancelled;
    }
}
