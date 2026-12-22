namespace MultiScreenRecorder.Models;

public sealed class AudioSourceOption
{
    public static AudioSourceOption None { get; } = new()
    {
        ProcessId = 0,
        DisplayName = "Không thu"
    };

    public uint ProcessId { get; init; }
    public string DisplayName { get; init; } = "";
    public bool IsActiveAudioSession { get; init; }

    public override string ToString() => DisplayName;
}
