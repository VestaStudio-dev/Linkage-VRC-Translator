using System.Text;

namespace VrcTranslator.Tests;

public class OscEncodingTests
{
    [Fact]
    public void Input_message_has_the_exact_bytes_VRChat_expects() =>
        Assert.Equal(
            Bytes("/chatbox/input\0\0" + ",sTF\0\0\0\0" + "hi\0\0"),
            Chatbox.EncodeOsc("/chatbox/input", "hi", true, false));

    [Theory]
    [InlineData(true, ",T\0\0")]
    [InlineData(false, ",F\0\0")]
    public void Typing_message_carries_the_flag_in_its_type_tag(bool typing, string tags) =>
        Assert.Equal(Bytes("/chatbox/typing\0" + tags), Chatbox.EncodeOsc("/chatbox/typing", typing));

    [Theory]
    [InlineData("", "\0\0\0\0")]
    [InlineData("abc", "abc\0")]
    [InlineData("abcd", "abcd\0\0\0\0")] // A multiple of four still needs its terminating zero.
    [InlineData("abcdefgh", "abcdefgh\0\0\0\0")]
    public void Strings_are_zero_terminated_and_padded_to_four_bytes(string text, string padded) =>
        Assert.Equal(Bytes("/a\0\0" + ",s\0\0" + padded), Chatbox.EncodeOsc("/a", text));

    [Theory]
    [InlineData("你好", new byte[] { 0xE4, 0xBD, 0xA0, 0xE5, 0xA5, 0xBD, 0, 0 })]
    [InlineData("你好吗呀", new byte[] { 0xE4, 0xBD, 0xA0, 0xE5, 0xA5, 0xBD, 0xE5, 0x90, 0x97, 0xE5, 0x91, 0x80, 0, 0, 0, 0 })]
    public void Chinese_is_UTF8_and_padded_by_its_byte_count(string text, byte[] expected) =>
        Assert.Equal([.. Bytes("/a\0\0,s\0\0"), .. expected], Chatbox.EncodeOsc("/a", text));

    [Fact]
    public void Unsupported_argument_types_are_rejected() =>
        Assert.Throws<ArgumentException>(() => Chatbox.EncodeOsc("/a", 1.5));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
