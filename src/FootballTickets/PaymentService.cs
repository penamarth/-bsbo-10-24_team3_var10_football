namespace FootballTickets.PaymentProcessing;

public interface IPaymentService
{
    PaymentStatus ProcessPayment(int operationId, decimal amount);
    PaymentStatus ProcessPayout(int operationId, decimal amount);
    PaymentStatus GetStatus(int operationId);
}

// Имитирует внешний платёжный сервис. Никаких сетевых запросов и настоящих денег.
public class DemoPaymentService : IPaymentService
{
    public PaymentStatus NextResult { get; set; } = PaymentStatus.Succeeded;
    private readonly Dictionary<int, PaymentStatus> results = new();

    public PaymentStatus ProcessPayment(int operationId, decimal amount)
    {
        Console.WriteLine($"DemoPaymentService.ProcessPayment({operationId}, {amount}) [IPaymentService]");
        if (!results.ContainsKey(operationId)) results[operationId] = NextResult;
        Console.WriteLine($"  Имитация списания: {results[operationId]}");
        return results[operationId];
    }

    public PaymentStatus ProcessPayout(int operationId, decimal amount)
    {
        Console.WriteLine($"DemoPaymentService.ProcessPayout({operationId}, {amount}) [IPaymentService]");
        if (!results.ContainsKey(operationId)) results[operationId] = NextResult;
        Console.WriteLine($"  Имитация выплаты: {results[operationId]}");
        return results[operationId];
    }

    public PaymentStatus GetStatus(int operationId)
    {
        Console.WriteLine($"DemoPaymentService.GetStatus({operationId}) [IPaymentService]");
        return results.GetValueOrDefault(operationId, PaymentStatus.Unknown);
    }

    public void SetResult(int operationId, PaymentStatus status)
    {
        Console.WriteLine($"DemoPaymentService.SetResult({operationId}, {status})");
        if (!results.TryGetValue(operationId, out var previous) || previous != PaymentStatus.Unknown ||
            status is not (PaymentStatus.Succeeded or PaymentStatus.Declined or PaymentStatus.Unknown))
            throw new InvalidOperationException("Можно уточнить только неизвестный результат.");
        results[operationId] = status;
    }
}
