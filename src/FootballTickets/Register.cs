using FootballTickets.PaymentProcessing;

namespace FootballTickets;

// Касса воспроизводит порядок взаимодействия объектов на пяти диаграммах последовательности.
public class Register
{
    public int Id { get; }
    private readonly int stadiumId;
    private Sale? currentSale;
    private Refund? currentRefund;
    private readonly IPaymentService paymentService;

    // Эти ссылки соответствуют связям Register на диаграмме классов.
    private readonly StadiumRepository repository;
    private readonly TicketOfficeStore store;
    private readonly GroupSeatSelector selector;
    private static int nextId; // Общие идентификаторы объектов учебной программы.

    public Register(int id, int stadiumId, StadiumRepository repository, TicketOfficeStore store,
        IPaymentService paymentService)
    {
        Console.WriteLine($"Register: касса {id}");
        Id = id;
        this.stadiumId = stadiumId;
        this.repository = repository;
        this.store = store;
        this.paymentService = paymentService;
        selector = new GroupSeatSelector(new SameRowStrategy());
    }

    public Sale StartSale(int matchId)
    {
        Console.WriteLine($"Register.StartSale({matchId}) — касса {Id}");
        CheckNewSale();
        var stadium = repository.GetById(stadiumId);
        var match = stadium.GetMatch(matchId);
        if (!match.IsPublished) throw new InvalidOperationException("Матч не опубликован.");

        var sale = new Sale(++nextId, new List<int> { matchId }, DateTime.Now);
        currentSale = sale;
        store.SaveSale(sale);
        var freeSeats = stadium.GetFreeSeats(matchId, DateTime.Now);
        Console.WriteLine($"  Свободные места: {string.Join(", ", freeSeats.Select(seat => seat.Id))}");
        return sale;
    }

    public List<Seat> SuggestSeats(GroupRequest request)
    {
        Console.WriteLine($"Register.SuggestSeats() — касса {Id}");
        var sale = currentSale ?? throw new InvalidOperationException("Продажа не начата.");
        if (sale.Status is not (SaleStatus.Selecting or SaleStatus.Held) ||
            sale.PlanId.HasValue || sale.ReservationId.HasValue) return new List<Seat>();
        var stadium = repository.GetById(stadiumId);
        var match = stadium.GetMatch(sale.MatchIds.Single());
        var freeSeats = stadium.GetFreeSeats(match.Id, DateTime.Now);

        ISeatSelectionStrategy strategy = request.Mode switch
        {
            SeatSelectionMode.SameRow => new SameRowStrategy(),
            SeatSelectionMode.SameSector => new SameSectorStrategy(),
            _ => throw new InvalidOperationException("Неизвестный режим подбора.")
        };
        selector.SetStrategy(strategy);
        var seats = selector.Suggest(freeSeats, match.Layout, request) ?? new List<Seat>();
        Console.WriteLine($"  Предложение: {string.Join(", ", seats.Select(seat => seat.Id))}; сумма {seats.Sum(seat => seat.Price)}");
        return seats;
    }

    public bool ConfirmSeats(List<int> seatIds)
    {
        Console.WriteLine($"Register.ConfirmSeats({string.Join(", ", seatIds)}) — касса {Id}");
        var sale = currentSale ?? throw new InvalidOperationException("Продажа не начата.");
        var now = DateTime.Now;
        if (sale.Status is not (SaleStatus.Selecting or SaleStatus.Held) || sale.ReservationId.HasValue ||
            seatIds.Count == 0 || (sale.PlanId.HasValue && seatIds.Count != 1) || sale.HoldExpiresAt <= now)
            return false;
        var stadium = repository.GetById(stadiumId);
        foreach (int matchId in sale.MatchIds)
            if (!stadium.GetMatch(matchId).CanSelectSeats(now)) return false;

        stadium.ExpireAllocations(now);
        DateTime until = sale.HoldExpiresAt ?? now.AddMinutes(10);
        if (!stadium.TryHold(sale.MatchIds, seatIds, sale.Id, until))
        {
            Console.WriteLine("  Набор недоступен, прежние удержания не изменены.");
            return false;
        }

        var items = new List<SaleItem>();
        foreach (int seatId in seatIds)
        {
            var seat = stadium.GetSeat(seatId);
            foreach (int matchId in sale.MatchIds)
                items.Add(new SaleItem(matchId, seatId, seat.Price));
        }
        sale.SetSelection(items, until);
        repository.Save(stadium);
        store.SaveSale(sale);
        Console.WriteLine($"  Сумма: {sale.Total}, оплатить до {sale.HoldExpiresAt:HH:mm:ss}");
        return true;
    }

    public PaymentStatus MakePayment()
    {
        Console.WriteLine($"Register.MakePayment() — касса {Id}");
        var sale = currentSale ?? throw new InvalidOperationException("Продажа не начата.");
        if (sale.Status == SaleStatus.Completed) return PaymentStatus.Succeeded;
        if (sale.Status == SaleStatus.PaymentPending)
        {
            Console.WriteLine("  Нужно проверить прежнюю попытку. Новое списание запрещено.");
            return PaymentStatus.Unknown;
        }
        if (sale.Status != SaleStatus.Held || sale.Items.Count == 0) return PaymentStatus.Declined;
        if (!sale.HoldExpiresAt.HasValue || sale.HoldExpiresAt.Value <= DateTime.Now)
        {
            CancelSale();
            return PaymentStatus.Declined;
        }

        var stadium = repository.GetById(stadiumId);
        var payment = new Payment(++nextId, sale.Total, PaymentKind.Charge);
        sale.BeginPayment(payment);
        stadium.ProtectHolds(sale.Id, payment.Id);
        store.SaveSale(sale);
        repository.Save(stadium);

        var status = payment.Process(paymentService);
        return FinishSalePayment(sale, stadium, payment, status);
    }

    public PaymentStatus CheckPayment()
    {
        Console.WriteLine($"Register.CheckPayment() — касса {Id}");
        var sale = currentSale ?? throw new InvalidOperationException("Продажа не начата.");
        if (sale.Status == SaleStatus.Completed) return PaymentStatus.Succeeded;
        if (sale.Status != SaleStatus.PaymentPending) return PaymentStatus.Declined;
        var payment = sale.Payments.Last();
        var status = payment.CheckStatus(paymentService);
        return FinishSalePayment(sale, repository.GetById(stadiumId), payment, status);
    }

    public void CancelSale()
    {
        Console.WriteLine($"Register.CancelSale() — касса {Id}");
        var sale = currentSale ?? throw new InvalidOperationException("Продажа не начата.");
        if (sale.Status == SaleStatus.Cancelled) return;
        if (sale.Status is SaleStatus.PaymentPending or SaleStatus.Completed)
            throw new InvalidOperationException("Нельзя отменить оплаченную продажу или неизвестную оплату.");

        var stadium = repository.GetById(stadiumId);
        if (sale.ReservationId.HasValue)
        {
            var reservation = store.FindReservation(sale.ReservationId.Value);
            // Проверяем, что именно эта продажа всё ещё выкупает бронь.
            if (reservation.IsBuyoutOf(sale.Id))
            {
                var now = DateTime.Now;
                stadium.RestoreReservation(reservation, sale.Id, now);
                reservation.Restore(now);
                store.SaveReservation(reservation);
            }
        }
        else stadium.Release(AllocationOwner.Sale, sale.Id);

        sale.Cancel();
        repository.Save(stadium);
        store.SaveSale(sale);
    }

    public Sale BeginBuyout(int reservationId)
    {
        Console.WriteLine($"Register.BeginBuyout({reservationId}) — касса {Id}");
        CheckNewSale();
        var reservation = store.FindReservation(reservationId);
        var now = DateTime.Now;
        if (!reservation.IsActive(now)) throw new InvalidOperationException("Бронь не действует.");
        var stadium = repository.GetById(stadiumId);
        var sale = new Sale(++nextId, new List<int> { reservation.MatchId }, now, reservationId: reservation.Id);
        DateTime until = now.AddMinutes(10);

        if (!stadium.BeginBuyout(reservation, sale.Id, until))
            throw new InvalidOperationException("Выкуп брони невозможен.");
        reservation.BeginBuyout(sale.Id);
        var items = new List<SaleItem>();
        foreach (int seatId in reservation.SeatIds)
        {
            var seat = stadium.GetSeat(seatId);
            items.Add(new SaleItem(reservation.MatchId, seat.Id, seat.Price));
        }
        sale.SetSelection(items, until);
        currentSale = sale;
        repository.Save(stadium);
        store.SaveReservation(reservation);
        store.SaveSale(sale);
        Console.WriteLine($"  Выкуп брони: сумма {sale.Total}, оплатить до {until:HH:mm:ss}");
        return sale;
    }

    public Sale StartSubscription(int planId)
    {
        Console.WriteLine($"Register.StartSubscription({planId}) — касса {Id}");
        CheckNewSale();
        var plan = store.FindPlan(planId);
        var stadium = repository.GetById(stadiumId);
        var now = DateTime.Now;
        HashSet<int>? available = null;
        foreach (int matchId in plan.MatchIds)
        {
            stadium.GetMatch(matchId);
            var free = stadium.GetFreeSeats(matchId, now).Select(seat => seat.Id);
            if (available == null) available = free.ToHashSet();
            else available.IntersectWith(free);
        }
        Console.WriteLine($"  Места, свободные на всех матчах: {string.Join(", ", available ?? new HashSet<int>())}");
        var sale = new Sale(++nextId, plan.MatchIds, now, planId: plan.Id);
        currentSale = sale;
        store.SaveSale(sale);
        return sale;
    }

    public Reservation CreateReservation(int matchId, List<int> seatIds)
    {
        Console.WriteLine($"Register.CreateReservation({matchId}) — касса {Id}");
        var stadium = repository.GetById(stadiumId);
        var match = stadium.GetMatch(matchId);
        var now = DateTime.Now;
        if (!match.CanReserve(now)) throw new InvalidOperationException("Бронирование уже закрыто.");

        stadium.ExpireAllocations(now);
        var reservation = new Reservation(++nextId, matchId, seatIds, now.AddHours(24));
        if (!stadium.TryReserve(matchId, seatIds, reservation.Id, reservation.ExpiresAt))
            throw new InvalidOperationException("Нельзя забронировать весь набор мест.");

        repository.Save(stadium);
        store.SaveReservation(reservation);
        Console.WriteLine($"  Бронь {reservation.Id} действует до {reservation.ExpiresAt:dd.MM HH:mm:ss}");
        return reservation;
    }

    public void CancelReservation(int reservationId)
    {
        Console.WriteLine($"Register.CancelReservation({reservationId}) — касса {Id}");
        var reservation = store.FindReservation(reservationId);
        if (!reservation.IsActive(DateTime.Now)) throw new InvalidOperationException("Бронь нельзя отменить.");
        var stadium = repository.GetById(stadiumId);
        stadium.Release(AllocationOwner.Reservation, reservation.Id);
        reservation.Cancel();
        repository.Save(stadium);
        store.SaveReservation(reservation);
    }

    public Refund StartRefund(List<int> documentIds)
    {
        Console.WriteLine($"Register.StartRefund({string.Join(", ", documentIds)}) — касса {Id}");
        if (currentRefund?.Status is RefundStatus.Draft or RefundStatus.PaymentPending)
            throw new InvalidOperationException("Сначала завершите или отмените текущий возврат.");
        if (documentIds.Count == 0 || documentIds.Distinct().Count() != documentIds.Count)
            throw new InvalidOperationException("Укажите разные документы для возврата.");
        var stadium = repository.GetById(stadiumId);
        var documents = documentIds.Select(store.FindDocument).ToList();
        // Общий StartRefund принимает либо разовые билеты, либо ровно один абонемент.
        if (documents.Any(document => document is Subscription) && documents.Count != 1)
            throw new InvalidOperationException("Абонемент возвращается целиком отдельной операцией.");
        var now = DateTime.Now;
        foreach (var document in documents)
            if (!document.CanRefund(FirstMatchStart(document, stadium), now))
                throw new InvalidOperationException("Возврат документа запрещён.");

        var refund = new Refund(++nextId, documentIds, documents.Sum(document => document.PaidPrice));
        currentRefund = refund;
        store.SaveRefund(refund);
        return refund;
    }

    public PaymentStatus MakeRefund()
    {
        Console.WriteLine($"Register.MakeRefund() — касса {Id}");
        var refund = currentRefund ?? throw new InvalidOperationException("Возврат не начат.");
        if (refund.Status == RefundStatus.Completed) return PaymentStatus.Succeeded;
        if (refund.Status == RefundStatus.PaymentPending)
        {
            Console.WriteLine("  Нужно проверить прежнюю попытку выплаты.");
            return PaymentStatus.Unknown;
        }
        if (refund.Status != RefundStatus.Draft) return PaymentStatus.Declined;

        var stadium = repository.GetById(stadiumId);
        var documents = refund.DocumentIds.Select(store.FindDocument).ToList();
        var now = DateTime.Now;
        foreach (var document in documents)
            if (!document.CanRefund(FirstMatchStart(document, stadium), now)) return PaymentStatus.Declined;

        // Блокируем документы до выплаты. Если не удалось — снимаем только свои блокировки.
        var locked = new List<AdmissionDocument>();
        foreach (var document in documents)
        {
            if (!document.TryLockRefund(refund.Id))
            {
                foreach (var previous in locked) previous.UnlockRefund(refund.Id);
                return PaymentStatus.Declined;
            }
            locked.Add(document);
        }

        var payment = new Payment(++nextId, refund.Total, PaymentKind.Payout);
        refund.BeginPayout(payment);
        store.SaveRefund(refund);
        var status = payment.Process(paymentService);
        return FinishRefund(refund, stadium, status);
    }

    public PaymentStatus CheckRefund()
    {
        Console.WriteLine($"Register.CheckRefund() — касса {Id}");
        var refund = currentRefund ?? throw new InvalidOperationException("Возврат не начат.");
        if (refund.Status == RefundStatus.Completed) return PaymentStatus.Succeeded;
        if (refund.Status != RefundStatus.PaymentPending) return PaymentStatus.Declined;
        var status = refund.Payments.Last().CheckStatus(paymentService);
        return FinishRefund(refund, repository.GetById(stadiumId), status);
    }

    public void CancelRefund()
    {
        Console.WriteLine($"Register.CancelRefund() — касса {Id}");
        var refund = currentRefund ?? throw new InvalidOperationException("Возврат не начат.");
        refund.Cancel();
        store.SaveRefund(refund);
    }

    // Ниже только внутренние вспомогательные операции, чтобы MakePayment/CheckPayment
    // и MakeRefund/CheckRefund не дублировали завершение одного и того же сценария.
    private void CheckNewSale()
    {
        if (currentSale?.Status == SaleStatus.Held && currentSale.HoldExpiresAt <= DateTime.Now)
            CancelSale();
        if (currentSale?.Status is SaleStatus.Selecting or SaleStatus.Held or SaleStatus.PaymentPending)
            throw new InvalidOperationException("Сначала завершите или отмените текущую покупку.");
    }

    private PaymentStatus FinishSalePayment(Sale sale, Stadium stadium, Payment payment, PaymentStatus status)
    {
        if (status == PaymentStatus.Succeeded)
        {
            var documents = new List<AdmissionDocument>();
            if (sale.PlanId.HasValue)
                documents.Add(new Subscription(++nextId, sale.Id, sale.Total, sale.PlanId.Value,
                    sale.Items[0].SeatId, sale.MatchIds));
            else
                foreach (var item in sale.Items)
                    documents.Add(new Ticket(++nextId, sale.Id, item.QuotedPrice, item.MatchId, item.SeatId));

            stadium.ConfirmSale(sale.Id, documents);
            sale.Complete(documents);
            if (sale.ReservationId.HasValue)
            {
                var reservation = store.FindReservation(sale.ReservationId.Value);
                reservation.MarkRedeemed();
                store.SaveReservation(reservation);
            }
            repository.Save(stadium);
            store.SaveSale(sale);
        }
        else if (status == PaymentStatus.Declined)
        {
            stadium.UnprotectHolds(sale.Id, payment.Id);
            sale.PaymentDeclined();
            repository.Save(stadium);
            store.SaveSale(sale);
            if (sale.HoldExpiresAt <= DateTime.Now) CancelSale();
        }
        else store.SaveSale(sale); // Неизвестный результат: места по-прежнему защищены.
        Console.WriteLine($"  Результат оплаты: {status}");
        return status;
    }

    private DateTime FirstMatchStart(AdmissionDocument document, Stadium stadium)
    {
        if (document is Ticket ticket) return stadium.GetMatch(ticket.MatchId).StartAt;
        if (document is Subscription subscription)
            return subscription.MatchIds.Select(id => stadium.GetMatch(id).StartAt).Min();
        throw new InvalidOperationException("Неизвестный вид документа.");
    }

    private PaymentStatus FinishRefund(Refund refund, Stadium stadium, PaymentStatus status)
    {
        if (status == PaymentStatus.Succeeded)
        {
            foreach (int id in refund.DocumentIds)
            {
                var document = store.FindDocument(id);
                document.Invalidate(refund.Id);
                var owner = document is Ticket ? AllocationOwner.Ticket : AllocationOwner.Subscription;
                // Для абонемента тот же Release освобождает места всех включённых матчей.
                stadium.Release(owner, document.Id);
                store.SaveSale(store.FindSale(document.SaleId));
            }
            refund.Complete();
            repository.Save(stadium);
        }
        else if (status == PaymentStatus.Declined)
        {
            foreach (int id in refund.DocumentIds)
                store.FindDocument(id).UnlockRefund(refund.Id);
            refund.PayoutDeclined();
        }
        // При Unknown не аннулируем документы, не освобождаем места и не снимаем блокировку.
        store.SaveRefund(refund);
        Console.WriteLine($"  Результат выплаты: {status}");
        return status;
    }
}
