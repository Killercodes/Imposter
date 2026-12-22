// 1. Concrete class dependency (must have virtual methods)
public class FraudChecker
{
    public virtual bool IsFraud(decimal amount) => amount > 10000m;
}

// 2. Interface dependency
public interface IPaymentGateway
{
    bool SendToBank(decimal amount);
}

// 3. Service under test
public interface IPaymentService
{
    bool Charge(decimal amount);
    bool IsSystemHealthy();   // Returns bool, no parameters
    void ResetCache();        // Void, no parameters
}

public class RealPaymentService : IPaymentService
{
    private readonly ILogger<RealPaymentService> _logger;
    private readonly IPaymentGateway _gateway;
    private readonly FraudChecker _fraudChecker;

    public RealPaymentService(ILogger<RealPaymentService> logger, IPaymentGateway gateway, FraudChecker fraudChecker)
    {
        _logger = logger;
        _gateway = gateway;
        _fraudChecker = fraudChecker;
    }

    public bool Charge(decimal amount)
    {
        if (_fraudChecker.IsFraud(amount)) return false;
        return _gateway.SendToBank(amount);
    }

    public bool IsSystemHealthy()
    {
        // Implementation for checking system health
        return true;
    }

    public void ResetCache()
    {
        // Implementation for resetting cache
    }
}
