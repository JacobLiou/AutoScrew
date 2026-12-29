namespace UDL.Delta.IemdSd.Exceptions;

/// <summary>Wait for tightening finish status (0x1F5D / legacy) exceeded the cycle timeout.</summary>
public sealed class IemdSdTighteningFinishTimeoutException : IemdSdCommunicationException
{
    public IemdSdTighteningFinishTimeoutException(string message)
        : base(message)
    {
    }
}
