using FootballTickets.PaymentProcessing;

namespace FootballTickets;

public enum PaymentKind { Charge, Payout } //charge - списание у покупатея, payout - возврат 
public enum PaymentStatus { Prepared, Succeeded, Declined, Unknown }

public class Payment
{
    public int Id { get; }
    public decimal Amount { get; }
    public PaymentKind Kind { get; }
    public PaymentStatus Status { get; private set; } = PaymentStatus.Prepared;
//  prepared - Операция создана, но ещё не отправлена
    public Payment(int id, decimal amount, PaymentKind kind)
    {
        Console.WriteLine($"Payment: операция {id}, {kind}, сумма {amount}");
        Id = id;
        Amount = amount;
        Kind = kind;
    }

    public PaymentStatus Process(IPaymentService service)
    {
        Console.WriteLine($"Payment.Process({Id})");
        // Одна попытка отправляется только один раз, даже если её вызвали повторно.
        if (Status != PaymentStatus.Prepared) return Status;
        if (Kind == PaymentKind.Charge)
        {
            Status = service.ProcessPayment(Id, Amount);
        }
        else
        {
            Status = service.ProcessPayout(Id, Amount);
        }
        return Status;
    }

    public PaymentStatus CheckStatus(IPaymentService service)
    {
        Console.WriteLine($"Payment.CheckStatus({Id})");
        if (Status != PaymentStatus.Unknown) return Status;
        Status = service.GetStatus(Id);
        return Status;
    }
}
