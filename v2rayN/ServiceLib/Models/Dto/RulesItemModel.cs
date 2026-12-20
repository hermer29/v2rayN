namespace ServiceLib.Models.Dto;

public class RulesItemModel : RulesItem, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string InboundTags { get; set; }
    public string Ips { get; set; }
    public string Domains { get; set; }
    public string Protocols { get; set; }
    public string RuleTypeName { get; set; }
    public long? HitCount { get; private set; }
    public string? LastMatch { get; private set; }

    public void SetDiagnostics(long? count, string? lastMatch)
    {
        if (HitCount != count)
        {
            HitCount = count;
            PropertyChanged?.Invoke(this, new(nameof(HitCount)));
        }
        if (LastMatch != lastMatch)
        {
            LastMatch = lastMatch;
            PropertyChanged?.Invoke(this, new(nameof(LastMatch)));
        }
    }
}
