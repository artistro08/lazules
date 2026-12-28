using MusicAssistant.Sendspin;
using Xunit;

namespace MusicAssistant.Tests;

/// <summary>
/// Large messages are rare, so a mistake in the fragment format would only show up as a dropped connection now and
/// then. These check the wire format from the specification and that every malformed sequence is refused.
/// </summary>
public sealed class FragmentAssemblerTests
{
    [Fact]
    public void Splits_into_the_wire_format_of_the_specification()
    {
        // Type 0 with five bytes of data, at most three bytes behind each fragment's header.
        List<byte[]> fragments = FragmentAssembler.Split([0, 10, 11, 12, 13, 14], 5);

        Assert.Equal(2, fragments.Count);
        Assert.Equal(new byte[] { 1, 0b10, 0, 10, 11 }, fragments[0]);
        Assert.Equal(new byte[] { 1, 0b01, 12, 13, 14 }, fragments[1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(1000)]
    public void Puts_split_messages_back_together(int length)
    {
        byte[] message = [4, .. Enumerable.Range(0, length).Select(i => (byte)i)];
        var assembler  = new FragmentAssembler(10_000);

        byte[]? whole = null;
        foreach (byte[] fragment in FragmentAssembler.Split(message, 10))
        {
            Assert.Null(whole);
            whole = assembler.Add(fragment);
        }

        Assert.Equal(message, whole);
        Assert.False(assembler.InProgress);
    }

    [Theory]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 1, 0b10 })]
    [InlineData(new byte[] { 1, 0b10, 1, 9 })]
    [InlineData(new byte[] { 1, 0b110, 0, 9 })]
    [InlineData(new byte[] { 1, 0b01, 9 })]
    public void Refuses_a_malformed_start(byte[] fragment)
    {
        Assert.Throws<FormatException>(() => new FragmentAssembler(100).Add(fragment));
    }

    [Fact]
    public void Refuses_a_first_fragment_inside_another_message()
    {
        var assembler = new FragmentAssembler(100);
        assembler.Add([1, 0b10, 0, 9]);

        Assert.True(assembler.InProgress);
        Assert.Throws<FormatException>(() => assembler.Add([1, 0b10, 0, 9]));
    }

    [Fact]
    public void Refuses_a_message_above_the_limit()
    {
        var assembler = new FragmentAssembler(4);
        assembler.Add([1, 0b10, 0, 1, 2]);

        Assert.Throws<FormatException>(() => assembler.Add([1, 0b00, 3, 4]));
    }
}
