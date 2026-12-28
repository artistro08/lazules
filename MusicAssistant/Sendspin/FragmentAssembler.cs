namespace MusicAssistant.Sendspin;

/// <summary>
/// Splits messages that don't fit one Noise transport message into fragments, and puts received ones back together.
///
/// A fragment is [1][flags][data], and the first one of a message is [1][flags][original type][data]. Only one
/// fragmented message is in flight per direction, so one assembler serves a whole connection. Not thread safe: the
/// connection calls it under its own lock.
/// </summary>
/// <remarks>
/// @link https://github.com/Sendspin/spec/blob/main/messaging.md#fragmentation
/// </remarks>
public sealed class FragmentAssembler
{
    /// <summary>The binary message type of every fragment.</summary>
    public const byte FragmentType = 1;

    private const byte LastFlag  = 0b01;
    private const byte FirstFlag = 0b10;

    private readonly int maxMessageBytes;

    private MemoryStream? buffer;

    /// <summary>Creates an assembler that refuses messages above a size.</summary>
    /// <param name="maxMessageBytes">Largest reassembled message to accept, so a peer can't fill memory.</param>
    public FragmentAssembler(int maxMessageBytes) => this.maxMessageBytes = maxMessageBytes;

    /// <summary>Whether a fragmented message has started and its last fragment hasn't arrived.</summary>
    public bool InProgress => buffer is not null;

    /// <summary>Adds a received fragment.</summary>
    /// <param name="fragment">The decrypted fragment, starting with its type byte.</param>
    /// <returns>The whole message starting with its original type byte, or <see langword="null"/> while more fragments follow.</returns>
    /// <exception cref="FormatException">The fragment breaks the sequence rules or the message is too large; the connection must close.</exception>
    public byte[]? Add(ReadOnlySpan<byte> fragment)
    {
        if ((fragment.Length < 2) || ((fragment[1] & ~(FirstFlag | LastFlag)) != 0))
        {
            throw new FormatException("Malformed fragment");
        }

        bool first = (fragment[1] & FirstFlag) != 0;
        bool last  = (fragment[1] & LastFlag) != 0;
        if (first == InProgress)
        {
            throw new FormatException("Fragment out of sequence");
        }

        if (first)
        {
            if ((fragment.Length < 3) || (fragment[2] == FragmentType))
            {
                throw new FormatException("Malformed first fragment");
            }
            buffer = new MemoryStream();
        }

        // The first fragment's data starts at the original type byte, so the buffer ends up as the whole message.
        buffer!.Write(fragment[2..]);
        if (buffer.Length > maxMessageBytes)
        {
            buffer = null;
            throw new FormatException("Fragmented message too large");
        }

        if (!last)
        {
            return null;
        }

        byte[] whole = buffer.ToArray();
        buffer = null;
        return whole;
    }

    /// <summary>Splits a message into fragments in send order.</summary>
    /// <param name="message">The message, starting with its type byte.</param>
    /// <param name="maxFragmentBytes">Largest fragment allowed, its own header included.</param>
    /// <returns>The fragments to encrypt and send.</returns>
    public static List<byte[]> Split(ReadOnlySpan<byte> message, int maxFragmentBytes)
    {
        List<byte[]> fragments = [];
        int capacity = maxFragmentBytes - 2;
        for (int start = 0; start < message.Length; start += capacity)
        {
            int  take  = Math.Min(capacity, message.Length - start);
            byte flags = (byte)((start == 0 ? FirstFlag : 0) | (start + take == message.Length ? LastFlag : 0));
            fragments.Add([FragmentType, flags, .. message.Slice(start, take)]);
        }
        return fragments;
    }
}
