namespace Backend.Data;

public sealed class PlaybackProgress
{
    public string UserId { get; set; } = "";
    public string VideoId { get; set; } = "";
    public double PositionSeconds { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
