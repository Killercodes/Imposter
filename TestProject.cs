namespace TestProject1
{
    public class Tests
    {
        [SetUp]
        public void Setup()
        {
        }

        [Test]
        public void Test1()
        {
            Assert.Pass();
        }

        [Test]
        public void PaymentGatewayTest()
        {
            // Mock the concrete class
            var (fraudMock, fraudCtrl) = Imposter.ForClass<FraudChecker>();
            fraudCtrl.SetupReturn(f => f.IsFraud(default), (decimal amt) => false);

            // Mock the interface
            var (gatewayMock, gatewayCtrl) = Imposter.ForInterface<IPaymentGateway>();
            gatewayCtrl.SetupReturn(nameof(IPaymentGateway.SendToBank), (decimal amt) => true);
            
            // Mock the service interface
            var (serviceMock, pserviceCtrl) = Imposter.ForInterface<IPaymentService>();
            pserviceCtrl.SetupReturn(f => f.IsSystemHealthy(), () => true);
            pserviceCtrl.SetupReturn(f => f.IsSystemHealthy(), true);
            pserviceCtrl.SetupReturn(f => f.ResetCache(), () => Console.WriteLine("Cache cleared!"));
            serviceMock.IsSystemHealthy(); // Returns true

            // Instantiate real service & wrap it in an Interface Spy
            var realService = new RealPaymentService(NullLogger<RealPaymentService>.Instance, gatewayMock, fraudMock);
            var (serviceSpy, serviceCtrl) = Imposter.ForInterface<IPaymentService>(realService);

            // Execute & Verify
            bool result = serviceSpy.Charge(500m); // Returns true
            Console.WriteLine($"Gateway called: {gatewayCtrl.Invocations.Count} time(s)");
        }
    }
}
