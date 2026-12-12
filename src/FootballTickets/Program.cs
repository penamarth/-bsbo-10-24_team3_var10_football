using FootballTickets.PaymentProcessing;

namespace FootballTickets;

public static class Program
{
    public static void Main()
    {
        int checks = 0;

        // Все сценарии запускаются автоматически; отдельного меню или пользовательского ввода нет.
        void Section(string name) => Console.WriteLine($"\n========== {name} ==========\n");

        void Assert(bool condition, string description)
        {
            if (!condition) throw new Exception($"ТЕСТ НЕ ПРОШЁЛ: {description}");
            checks++;
            Console.WriteLine($"  [OK] {description}");
        }

        void Rejects(Action action, string description)
        {
            bool rejected = false;
            try { action(); }
            catch (InvalidOperationException exception)
            {
                rejected = true;
                Console.WriteLine($"  Ожидаемый отказ: {exception.Message}");
            }
            Assert(rejected, description);
        }

        Section("1. Подготовка стадиона — Прототип");
        var now = DateTime.Now;
        var seats = new List<Seat>
        {
            new(1, "A", 1, 1, 800), new(2, "A", 1, 2, 800),
            new(3, "A", 1, 3, 800), new(4, "A", 1, 4, 800),
            new(5, "A", 2, 1, 600), new(6, "A", 2, 2, 600),
            new(7, "B", 1, 1, 1000), new(8, "B", 1, 2, 1000)
        };
        var template = new StadiumLayout(
            new Dictionary<string, List<int>> { ["A"] = [1, 2, 3, 4, 5, 6], ["B"] = [7, 8] },
            new Dictionary<int, List<int>>
            {
                [1] = [2], [2] = [1], [3] = [4], [4] = [3],
                [5] = [6], [6] = [5], [7] = [8], [8] = [7]
            });
        // Между креслами 2 и 3 есть проход, хотя их номера последовательные. [1] [2]   ПРОХОД   [3] [4]
        var stadium = new Stadium(1, "Арена", seats, template);
        var stadiumRepository = new StadiumRepository();
        stadiumRepository.Save(stadium);
        var match1 = stadium.CreateMatch(101, now.AddDays(2));
        match1.CloseSector("B");
        match1.Publish();
        var match2 = stadium.CreateMatch(102, now.AddDays(3));
        match2.Publish();
        var closeMatch = stadium.CreateMatch(103, now.AddMinutes(10));
        closeMatch.Publish();
        stadiumRepository.Save(stadium);

        Assert(!ReferenceEquals(match1.Layout, match2.Layout) &&
               !ReferenceEquals(match1.Layout, template), "У матчей независимые копии схемы");
        Assert(!match1.Layout.IsSeatOpen(7) && match2.Layout.IsSeatOpen(7) && template.IsSeatOpen(7),
            "Закрытие сектора одного матча не меняет другой матч и эталон");
        Rejects(() => match1.CloseSector("A"), "Опубликованная схема неизменяема");

        var store = new TicketOfficeStore();
        var plan = new SubscriptionPlan(1, "Два домашних матча", [101, 102]);
        store.SavePlan(plan);
        var paymentService = new DemoPaymentService();
        // Две кассы пользуются одними и теми же объектами хранилищ и платёжной службы.
        var cash1 = new Register(1, stadium.Id, stadiumRepository, store, paymentService);
        var cash2 = new Register(2, stadium.Id, stadiumRepository, store, paymentService);

        bool IsFree(int matchId, int seatId) => stadium.GetFreeSeats(matchId, DateTime.Now)
            .Any(seat => seat.Id == seatId);

        Section("2. Продажа билетов — Стратегия, подбор и удержание");
        var sale = cash1.StartSale(101);
        Assert(cash1.MakePayment() == PaymentStatus.Declined && sale.Payments.Count == 0,
            "Пустую покупку оплатить нельзя");
        Assert(cash1.SuggestSeats(new GroupRequest(3, "A", 3000, SeatSelectionMode.SameRow)).Count == 0,
            "Три соседних кресла не найдены: алгоритм учитывает проход");
        var sectorSeats = cash1.SuggestSeats(new GroupRequest(3, "A", 2200, SeatSelectionMode.SameSector));
        Assert(sectorSeats.Count == 3 && sectorSeats.Sum(seat => seat.Price) <= 2200 &&
            sectorSeats.All(seat => seat.Sector == "A"), "После смены стратегии найдены три места в одном секторе");
        Assert(cash1.SuggestSeats(new GroupRequest(3, "A", 100, SeatSelectionMode.SameSector)).Count == 0,
            "Учитывается общий бюджет покупателя");
        var suggested = cash1.SuggestSeats(new GroupRequest(2, "A", 1600, SeatSelectionMode.SameRow));
        Assert(suggested.Select(seat => seat.Id).SequenceEqual(new[] { 1, 2 }), "Найдена пара соседних мест");
        Assert(IsFree(101, 1), "Предложение само по себе ничего не закрепляет");
        Assert(cash1.ConfirmSeats(suggested.Select(seat => seat.Id).ToList()), "Касса 1 удержала весь набор");
        var deadline = sale.HoldExpiresAt;

        cash2.StartSale(101);
        Assert(!cash2.ConfirmSeats([2, 3]) && IsFree(101, 3),
            "Касса 2 не может занять чужое место; частичного удержания нет");
        Assert(cash2.ConfirmSeats([3]), "Касса 2 удержала другое место");
        Assert(!cash1.ConfirmSeats([2, 3]) && sale.Items.Select(item => item.SeatId).SequenceEqual(new[] { 1, 2 }),
            "Неудачная замена сохраняет прежний набор");
        cash2.CancelSale();
        Assert(cash1.ConfirmSeats([3, 4]) && sale.HoldExpiresAt == deadline && IsFree(101, 1),
            "Успешная замена освобождает старые места и не продлевает срок");

        paymentService.NextResult = PaymentStatus.Succeeded;
        Assert(cash1.MakePayment() == PaymentStatus.Succeeded && sale.Status == SaleStatus.Completed,
            "Покупка успешно оплачена");
        var tickets = sale.Documents.OfType<Ticket>().ToList();
        Assert(tickets.Count == 2 && sale.Total == 1600 && !IsFree(101, 3) && !IsFree(101, 4),
            "Выпущен отдельный билет на каждое место");
        Assert(cash1.CheckPayment() == PaymentStatus.Succeeded && sale.Documents.Count == 2 && sale.Payments.Count == 1,
            "Повторная проверка не выпускает новые билеты и не списывает деньги");
        Rejects(cash1.CancelSale, "Завершённая продажа не отменяется");

        cash2.StartSale(102);
        Assert(cash2.ConfirmSeats([3]), "То же физическое кресло свободно на другом матче");
        cash2.CancelSale();

        Section("3. Бронирование мест и выкуп брони");
        var cancelledReservation = cash2.CreateReservation(101, [1, 2]);
        Assert(cancelledReservation.IsActive(DateTime.Now) && !IsFree(101, 1) && !IsFree(101, 2),
            "Создана самостоятельная бронь без оплаты");
        cash2.CancelReservation(cancelledReservation.Id);
        Assert(cancelledReservation.Status == ReservationStatus.Cancelled && IsFree(101, 1),
            "При отмене брони места освобождаются");

        var reservation = cash2.CreateReservation(101, [1, 2]);
        var cancelledBuyout = cash1.BeginBuyout(reservation.Id);
        cash1.CancelSale();
        Assert(cancelledBuyout.Status == SaleStatus.Cancelled && reservation.IsActive(DateTime.Now) && !IsFree(101, 1),
            "Отмена выкупа восстановила исходную бронь");

        var buyout = cash2.BeginBuyout(reservation.Id);
        paymentService.NextResult = PaymentStatus.Declined;
        Assert(cash2.MakePayment() == PaymentStatus.Declined && buyout.Status == SaleStatus.Held &&
            reservation.Status == ReservationStatus.InBuyout, "Отказ оплаты допускает повторную попытку");
        paymentService.NextResult = PaymentStatus.Unknown;
        Assert(cash2.MakePayment() == PaymentStatus.Unknown, "Получен неизвестный результат оплаты");
        var pendingPayment = buyout.Payments.Last();
        Assert(cash2.CheckPayment() == PaymentStatus.Unknown && cash2.MakePayment() == PaymentStatus.Unknown &&
            buyout.Payments.Count == 2, "Проверяется прежняя попытка; нового списания нет");
        Rejects(cash2.CancelSale, "Покупку нельзя отменить при неизвестной оплате");
        stadium.ExpireAllocations(buyout.HoldExpiresAt!.Value.AddMinutes(1));
        Assert(!IsFree(101, 1), "Даже после истечения срока места защищены неизвестным платежом");
        cash1.StartSale(101);
        Assert(!cash1.ConfirmSeats([1]), "Другая касса не может занять защищённое место");
        cash1.CancelSale();

        paymentService.SetResult(pendingPayment.Id, PaymentStatus.Succeeded);
        Assert(cash2.CheckPayment() == PaymentStatus.Succeeded && reservation.Status == ReservationStatus.Redeemed &&
            buyout.Documents.Count == 2, "Подтверждение оплаты завершает выкуп и закрывает бронь");

        Section("4. Проверка сроков без настоящего ожидания");
        var expiringReservation = cash1.CreateReservation(101, [5]);
        var expiringBuyout = cash1.BeginBuyout(expiringReservation.Id);
        stadium.ExpireAllocations(expiringBuyout.HoldExpiresAt!.Value.AddSeconds(1));
        Assert(expiringReservation.Status == ReservationStatus.Active && !IsFree(101, 5),
            "Просроченный выкуп возвращает места в действующую бронь");
        cash1.CancelSale();
        cash1.CancelReservation(expiringReservation.Id);
        Assert(IsFree(101, 5), "После отмены восстановленной брони место свободно");

        DateTime shortHold = DateTime.Now.AddMinutes(1);
        Assert(stadium.TryHold([102], [8], 99999, shortHold), "Создано демонстрационное временное удержание");
        stadium.ExpireAllocations(shortHold.AddSeconds(1));
        Assert(IsFree(102, 8), "Обычное истёкшее удержание освобождено");
        Rejects(() => cash1.CreateReservation(103, [1]), "Бронь запрещена менее чем за 25 часов до матча");
        cash1.StartSale(closeMatch.Id);
        Assert(!cash1.ConfirmSeats([1]), "Новый выбор мест запрещён за 15 минут до начала");
        cash1.CancelSale();

        Section("5. Продажа абонемента");
        var passSale = cash1.StartSubscription(plan.Id);
        Assert(!cash1.ConfirmSeats([3]) && IsFree(102, 3),
            "Если место занято хотя бы на одном матче, удержание абонемента не создаётся");
        Assert(!cash1.ConfirmSeats([5, 6]), "Абонемент оформляется только на одно физическое место");
        Assert(cash1.ConfirmSeats([5]) && passSale.Items.Count == 2 && passSale.Total == 1200,
            "Одно место удержано на всех матчах; рассчитана общая цена");
        paymentService.NextResult = PaymentStatus.Succeeded;
        Assert(cash1.MakePayment() == PaymentStatus.Succeeded, "Абонемент оплачен");
        var subscription = (Subscription)passSale.Documents.Single();
        Assert(subscription.MatchIds.SequenceEqual(new[] { 101, 102 }) &&
            !IsFree(101, 5) && !IsFree(102, 5), "Выпущен один абонемент на оба матча");

        Section("6. Возврат билетов");
        var refund = cash1.StartRefund([tickets[0].Id]);
        var competingRefund = cash2.StartRefund([tickets[0].Id]);
        paymentService.NextResult = PaymentStatus.Unknown;
        Assert(cash1.MakeRefund() == PaymentStatus.Unknown && tickets[0].RefundLockId == refund.Id,
            "Неизвестная выплата блокирует возвращаемый билет");
        Assert(cash2.MakeRefund() == PaymentStatus.Declined && competingRefund.Payments.Count == 0,
            "В другом окне повторная выплата запрещена");
        cash2.CancelRefund();
        Rejects(cash1.CancelRefund, "Ожидающий результат возврата нельзя отменить");
        Assert(cash1.MakeRefund() == PaymentStatus.Unknown && cash1.CheckRefund() == PaymentStatus.Unknown &&
            refund.Payments.Count == 1 && !IsFree(101, tickets[0].SeatId), "Место защищено, повторной выплаты нет");
        paymentService.SetResult(refund.Payments.Single().Id, PaymentStatus.Succeeded);
        Assert(cash1.CheckRefund() == PaymentStatus.Succeeded && refund.Status == RefundStatus.Completed,
            "Получено подтверждение выплаты");
        Assert(tickets[0].Status == DocumentStatus.Refunded && IsFree(101, tickets[0].SeatId) &&
            tickets[1].Status == DocumentStatus.Active && !IsFree(101, tickets[1].SeatId),
            "Освобождено только возвращённое место, второй билет действует");
        Assert(store.FindRefund(refund.Id).Total == tickets[0].PaidPrice && cash1.CheckRefund() == PaymentStatus.Succeeded &&
            refund.Payments.Count == 1, "Сохранена фактически уплаченная цена, повторной выплаты нет");
        Rejects(() => cash2.StartRefund([tickets[0].Id]), "Уже возвращённый билет нельзя вернуть ещё раз");
        var abandonedRefund = cash1.StartRefund([tickets[1].Id]);
        cash1.CancelRefund();
        Assert(abandonedRefund.Status == RefundStatus.Cancelled && tickets[1].Status == DocumentStatus.Active,
            "Отмена до выплаты сохраняет право посещения");

        paymentService.NextResult = PaymentStatus.Succeeded;
        var groupRefund = cash1.StartRefund(buyout.Documents.Select(document => document.Id).ToList());
        Assert(cash1.MakeRefund() == PaymentStatus.Succeeded && groupRefund.Status == RefundStatus.Completed &&
            IsFree(101, 1) && IsFree(101, 2), "В одной операции возвращены несколько билетов");

        Section("7. Возврат абонемента");
        Rejects(() => cash2.StartRefund([subscription.Id, tickets[1].Id]),
            "Возврат абонемента не смешивается с возвратом разовых билетов");
        Assert(!subscription.CanRefund(now.AddMinutes(-1), now), "После начала первого матча возврат запрещён");
        var passRefund = cash2.StartRefund([subscription.Id]);
        paymentService.NextResult = PaymentStatus.Declined;
        Assert(cash2.MakeRefund() == PaymentStatus.Declined && subscription.RefundLockId == null &&
            subscription.Status == DocumentStatus.Active && !IsFree(101, 5), "При отказе выплаты абонемент сохраняет силу");
        paymentService.NextResult = PaymentStatus.Succeeded;
        Assert(cash2.MakeRefund() == PaymentStatus.Succeeded && passRefund.Status == RefundStatus.Completed,
            "Повторная выплата после подтверждённого отказа успешна");
        Assert(subscription.Status == DocumentStatus.Refunded && IsFree(101, 5) && IsFree(102, 5),
            "Возврат абонемента освобождает место на всех включённых матчах");

        Console.WriteLine($"\n========== ТЕСТЫ ПРОЙДЕНЫ: {checks} проверок ==========\n");
    }
}
