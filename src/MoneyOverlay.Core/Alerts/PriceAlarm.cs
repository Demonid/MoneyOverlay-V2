namespace MoneyOverlay.Core.Alerts;

public enum AlarmCondition
{
    Below,
    Above
}

public sealed class PriceAlarm
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string AssetId { get; set; } = "BTC";
    public AlarmCondition Condition { get; set; } = AlarmCondition.Below;
    public decimal TargetPrice { get; set; }
    public string TargetDisplay { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool Triggered { get; set; }
    public string Note { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastTriggeredAtUtc { get; set; }

    public void Reset()
    {
        Enabled = true;
        Triggered = false;
        LastTriggeredAtUtc = null;
    }
}
