using System.Security.Cryptography;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>
/// Tiny models in the same format as the real voices, which are too large for tests. They only hum, but the
/// speech library treats them like the real ones, so that the settings it is given can be checked.
/// </summary>
public static class ToyVoices
{
    public const int SampleRate = 44100;
    private const int Float = 1, Long = 7, Hop = 64;

    /// <summary>The sound gets longer with the text and with the number of the speaker.</summary>
    public static NaturalVoice Supertonic(string folder, int speaker = 0)
    {
        const string name = "toy-supertonic";
        Write(folder, name, "tts.json", Encoding.UTF8.GetBytes(
            $$$"""{"ae":{"sample_rate":{{{SampleRate}}},"base_chunk_size":{{{Hop}}}},"ttl":{"chunk_compress_factor":1,"latent_dim":1}}"""));
        Write(folder, name, "unicode_indexer.bin", Enumerable.Range(0, 65536).SelectMany(BitConverter.GetBytes).ToArray());

        long[] shapes = [10, 1, 1, 10, 1, 1];
        var styles = Enumerable.Range(0, 20).Select(i => i % 10 * 0.1f);
        Write(folder, name, "voice.bin", [.. shapes.SelectMany(BitConverter.GetBytes), .. styles.SelectMany(BitConverter.GetBytes)]);

        Write(folder, name, "duration_predictor.int8.onnx", Model(
            [("text_ids", Long), ("style_dp", Float), ("text_mask", Float)], "duration",
            [Node("ReduceSum", ["text_mask"], "letters", ("keepdims", 0)), Node("Mul", ["letters", "each"], "text"),
             Node("ReduceSum", ["style_dp"], "style", ("keepdims", 0)), Node("Add", ["text", "style"], "sum"),
             Node("Reshape", ["sum", "one"], "duration")],
            [Tensor("each", 0.02f), Tensor("one", 1L)]));
        Write(folder, name, "text_encoder.int8.onnx", Model(
            [("text_ids", Long), ("style_ttl", Float), ("text_mask", Float)], "text_emb", [Node("Identity", ["text_mask"], "text_emb")], []));
        Write(folder, name, "vector_estimator.int8.onnx", Model(
            [("noisy_latent", Float), ("text_emb", Float), ("style_ttl", Float), ("latent_mask", Float), ("text_mask", Float),
             ("current_step", Float), ("total_step", Float)], "denoised", [Node("Identity", ["noisy_latent"], "denoised")], []));
        Write(folder, name, "vocoder.int8.onnx", Model(
            [("latent", Float)], "wav", [Node("Tile", ["latent", "hop"], "wav")], [Tensor("hop", 1L, 1L, Hop)]));
        return Voice(folder, name, NaturalVoices.ManyLanguages.Languages, speaker);
    }

    private static void Write(string folder, string name, string file, byte[] content)
    {
        Directory.CreateDirectory(Path.Combine(folder, name));
        File.WriteAllBytes(Path.Combine(folder, name, file), content);
    }

    private static NaturalVoice Voice(string folder, string name, IReadOnlyList<string> languages, int speaker) =>
        new($"{name}:{speaker}", new VoiceModel(new ModelPackage(1, Directory.GetFiles(Path.Combine(folder, name)).Select(path =>
            new ModelFile($"{name}/{Path.GetFileName(path)}", new FileInfo(path).Length,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), "nowhere/toy")).ToArray()), languages), speaker);

    // ---- The parts of the ONNX format that are needed, see onnx.proto ----

    private static byte[] Model((string Name, int Type)[] inputs, string output, byte[][] nodes, byte[][] constants) =>
    [
        .. Field(1, 8), .. Field(8, Field(2, 13)),
        .. Field(7,
        [
            .. nodes.SelectMany(node => Field(1, node)), .. Field(2, "toy"u8.ToArray()), .. constants.SelectMany(constant => Field(5, constant)),
            .. inputs.SelectMany(input => Field(11, Value(input.Name, input.Type))), .. Field(12, Value(output, Float)),
        ]),
    ];

    private static byte[] Node(string kind, string[] inputs, string output, params (string Name, int Value)[] attributes) =>
    [
        .. inputs.SelectMany(input => Text(1, input)), .. Text(2, output), .. Text(4, kind),
        .. attributes.SelectMany(attribute => Field(5, [.. Text(1, attribute.Name), .. Field(3, attribute.Value), .. Field(20, 2)])),
    ];

    private static byte[] Value(string name, int type) => [.. Text(1, name), .. Field(2, Field(1, Field(1, type)))];

    private static byte[] Tensor(string name, float value) => [.. Field(2, Float), .. Text(8, name), .. Field(9, BitConverter.GetBytes(value))];

    private static byte[] Tensor(string name, params long[] values) =>
        [.. Field(1, values.Length), .. Field(2, Long), .. Text(8, name), .. Field(9, values.SelectMany(BitConverter.GetBytes).ToArray())];

    private static byte[] Text(int number, string text) => Field(number, Encoding.UTF8.GetBytes(text));
    private static byte[] Field(int number, long value) => [.. Varint(number << 3), .. Varint(value)];
    private static byte[] Field(int number, byte[] content) => [.. Varint(number << 3 | 2), .. Varint(content.Length), .. content];

    private static IEnumerable<byte> Varint(long value)
    {
        for (; value > 127; value >>= 7) yield return (byte)(value | 128);
        yield return (byte)value;
    }
}
