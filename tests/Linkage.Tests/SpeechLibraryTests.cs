using System.Collections.Concurrent;
using System.Text;

namespace VrcTranslator.Tests;

public sealed class SpeechLibraryTests
{
    [Fact]
    public void The_copy_asks_for_a_name_that_nobody_else_uses()
    {
        var folder = Directory.CreateTempSubdirectory("speech").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "onnxruntime.dll"), [1, 2, 3]);
            var speech = "before\0onnxruntime.dll\0KERNEL32.dll\0";
            File.WriteAllText(Path.Combine(folder, "sherpa-onnx-c-api.dll"), speech, Encoding.ASCII);

            // Several at once, as when the program is opened twice. On threads of their own, to leave those that all
            // the other tests share alone.
            var problems = new ConcurrentQueue<Exception>();
            var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
            {
                try
                {
                    SpeechLibrary.Rename(folder);
                }
                catch (Exception e)
                {
                    problems.Enqueue(e);
                }
            })).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
            Assert.Empty(problems);
            var copies = SpeechLibrary.Rename(folder);

            Assert.Equal(["linkage-ort.dll", "sherpa-onnx-c-api.dll"], Directory.GetFiles(copies).Select(Path.GetFileName).Order());
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(copies, "linkage-ort.dll")));
            Assert.Equal("before\0linkage-ort.dll\0KERNEL32.dll\0", File.ReadAllText(Path.Combine(copies, "sherpa-onnx-c-api.dll")));
            Assert.Equal(speech, File.ReadAllText(Path.Combine(folder, "sherpa-onnx-c-api.dll")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Another version of the library could be built in another way. Then this has to be looked at again.</summary>
    [Fact]
    public void The_library_that_is_shipped_names_the_other_one_exactly_once()
    {
        var speech = Directory.GetFiles(AppContext.BaseDirectory, "sherpa-onnx-c-api.dll", SearchOption.AllDirectories).First();
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(speech));
        Assert.Equal(2, text.Split("onnxruntime.dll\0").Length);
    }
}
