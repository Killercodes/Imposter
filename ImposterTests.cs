using System;
using System.Threading.Tasks;

namespace TestProject1
{
    public class CardDetails
    {
        public string CardHolder { get; set; } = string.Empty;
    }

    public interface IPaymentGateway
    {
        bool IsEnabled { get; set; }
        bool IsHealthy();
        void ProcessCreditCard(decimal amount, CardDetails card);
        string Charge(decimal amount);
        string Charge(string promoCode);
        bool TryParseReceipt(string input, out int receiptNumber);
        Task NotifyAsync(string email);
        Task<int> GetRetryCountAsync();
        ValueTask<string> GetRegionAsync();
    }

    public class PaymentGateway : IPaymentGateway
    {
        private readonly string _merchantId;

        public virtual bool IsEnabled { get; set; } = true;

        public PaymentGateway()
        {
            _merchantId = "DEFAULT";
        }

        public PaymentGateway(string merchantId)
        {
            _merchantId = merchantId;
        }

        public virtual bool IsHealthy()
        {
            return true;
        }

        public virtual void ProcessCreditCard(decimal amount, CardDetails card)
        {
            Console.WriteLine($"[Real-{_merchantId}] Charged {amount} to {card.CardHolder}");
        }

        public virtual string Charge(decimal amount)
        {
            return $"REAL-{_merchantId}-{amount}";
        }

        public virtual string Charge(string promoCode)
        {
            return $"REAL-{_merchantId}-PROMO-{promoCode}";
        }

        public virtual bool TryParseReceipt(string input, out int receiptNumber)
        {
            return int.TryParse(input, out receiptNumber);
        }

        public void NonVirtualCashPayment()
        {
            Console.WriteLine($"[Real-{_merchantId}] Cash payment (non-virtual)");
        }

        public virtual Task NotifyAsync(string email)
        {
            return Task.CompletedTask;
        }

        public virtual Task<int> GetRetryCountAsync()
        {
            return Task.FromResult(3);
        }

        public virtual ValueTask<string> GetRegionAsync()
        {
            return ValueTask.FromResult("IN-BLR");
        }
    }

    public sealed class SealedVault
    {
        public void Open() { }
    }

    public static class ImposterTests
    {
        public static async Task RunAllAsync()
        {
            Console.WriteLine("Running Imposter verification suite...");

            await TestInterfaceMockPropertiesAsyncAndVerifyAsync();
            TestInterfaceSpy();
            TestConcreteClassWithConstructorRefOutAndCallBase();
            TestValidationAndGuards();

            Console.WriteLine("All Imposter tests passed!");
        }

        private static async Task TestInterfaceMockPropertiesAsyncAndVerifyAsync()
        {
            var (mock, ctrl) = Imposter.ForInterface<IPaymentGateway>();

            // 1. Property Setup (Getter + Setter state tracking)
            ctrl.SetupProperty(g => g.IsEnabled, true);
            Assert(mock.IsEnabled == true, "Initial property value should be true");
            mock.IsEnabled = false;
            Assert(mock.IsEnabled == false, "Updated property value should be false");

            // 2. Parameterless static return & overloaded methods
            ctrl.SetupReturn(g => g.IsHealthy(), true);
            ctrl.SetupReturn(g => g.Charge(default(decimal)), (decimal amt) => $"MOCK-AMT-{amt}");
            ctrl.SetupReturn(g => g.Charge(default(string)!), (string code) => $"MOCK-PROMO-{code}");

            Assert(mock.IsHealthy() == true, "IsHealthy should return true");
            Assert(mock.Charge(50m) == "MOCK-AMT-50", "Decimal overload failed");
            Assert(mock.Charge("SAVE20") == "MOCK-PROMO-SAVE20", "String overload failed");

            // 3. Parameterless callback on parameterized method
            bool callbackRan = false;
            ctrl.SetupReturn(g => g.ProcessCreditCard(default, default!), () => { callbackRan = true; });
            mock.ProcessCreditCard(99m, new CardDetails { CardHolder = "Alice" });
            Assert(callbackRan, "Parameterless callback on parameterized method failed");

            // 4. Verify call counts
            ctrl.Verify(g => g.IsHealthy(), expectedTimes: 1);
            ctrl.Verify(g => g.Charge(default(decimal)), expectedTimes: 1);
            ctrl.Verify(g => g.ProcessCreditCard(default, default!), expectedTimes: 1);

            // 5. Unmocked Task, Task<T>, and ValueTask<T> defaults
            await mock.NotifyAsync("alice@example.com");
            int retries = await mock.GetRetryCountAsync();
            string region = await mock.GetRegionAsync();
            Assert(retries == 0, "Unmocked Task<int> should default to 0");
            Assert(region == null, "Unmocked ValueTask<string> should default to null");
        }

        private static void TestInterfaceSpy()
        {
            var realGateway = new PaymentGateway("SPY-MERCHANT");
            var (spy, ctrl) = Imposter.ForInterface<IPaymentGateway>(realTarget: realGateway);

            ctrl.SetupReturn(g => g.Charge(default(decimal)), (decimal amt) => $"SPY-OVERRIDE-{amt}");

            Assert(spy.Charge(10m) == "SPY-OVERRIDE-10", "Spy override failed");
            Assert(spy.Charge("VIP") == "REAL-SPY-MERCHANT-PROMO-VIP", "Spy forwarding to real target failed");
        }

        private static void TestConcreteClassWithConstructorRefOutAndCallBase()
        {
            var (classSpy, ctrl) = Imposter.ForClass<PaymentGateway>(callBase: true, ctorArgs: "CUSTOM-ID");

            ctrl.SetupReturn(g => g.IsHealthy(), false);

            // Mocked virtual method
            Assert(classSpy.IsHealthy() == false, "Mocked virtual method on class failed");

            // Unmocked virtual method falls back to base via callBase: true
            Assert(classSpy.Charge(25m) == "REAL-CUSTOM-ID-25", "callBase: true failed to invoke base virtual method");

            // Unmocked virtual method with 'out' parameter
            int dummy = 0;
            ctrl.SetupReturn(g => g.TryParseReceipt(default!, out dummy), new TryParseDelegate((string s, out int num) =>
            {
                num = 777;
                return true;
            }));

            bool parsed = classSpy.TryParseReceipt("ignored", out int parsedReceipt);
            Assert(parsed && parsedReceipt == 777, "out parameter writeback failed on concrete class proxy");
            Assert(classSpy.ToString()!.Contains("PaymentGateway_Mock_"), "System.Object ToString should remain intact");
        }

        private delegate bool TryParseDelegate(string input, out int receiptNumber);

        private static void TestValidationAndGuards()
        {
            // 1. Sealed class guard
            bool threwOnSealed = false;
            try
            {
                Imposter.ForClass<SealedVault>();
            }
            catch (NotSupportedException)
            {
                threwOnSealed = true;
            }
            Assert(threwOnSealed, "Sealed class should throw NotSupportedException");

            // 2. Non-virtual method guard
            var (_, ctrl) = Imposter.ForClass<PaymentGateway>();
            bool threwOnNonVirtual = false;
            try
            {
                ctrl.SetupReturn(g => g.NonVirtualCashPayment(), () => { });
            }
            catch (NotSupportedException)
            {
                threwOnNonVirtual = true;
            }
            Assert(threwOnNonVirtual, "Non-virtual method setup should throw NotSupportedException");

            // 3. Verify failure guard
            bool threwOnVerify = false;
            try
            {
                ctrl.Verify(g => g.IsHealthy(), expectedTimes: 1);
            }
            catch (Exception)
            {
                threwOnVerify = true;
            }
            Assert(threwOnVerify, "Verify should throw when expected call count does not match");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception($"Assertion failed: {message}");
            }
        }
    }
}
