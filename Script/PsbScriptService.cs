using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Yoshino_USC
{
    internal sealed class ScriptLine
    {
        public bool IsSceneHeader { get; init; }
        public string Speaker { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
    }

    internal sealed class ScriptLanguageOption
    {
        public string DisplayName { get; init; } = string.Empty;
        public string Code { get; init; } = string.Empty;
        public int VariantIndex { get; init; }
        public bool IsAuto { get; init; }

        public override string ToString() => DisplayName;
    }

    internal sealed class ScriptRawLine
    {
        public bool IsSceneHeader { get; init; }
        public string[] Texts { get; init; } = Array.Empty<string>();
        public string[] Speakers { get; init; } = Array.Empty<string>();
        public string FallbackSpeaker { get; init; } = string.Empty;
    }

    internal sealed class ScriptDocument
    {
        public string Title { get; init; } = string.Empty;
        public string PlainText { get; init; } = string.Empty;
        public IReadOnlyList<ScriptLine> Lines { get; init; } = Array.Empty<ScriptLine>();
        public IReadOnlyList<ScriptLanguageOption> Options { get; init; } = Array.Empty<ScriptLanguageOption>();
        public int AutoOptionIndex { get; init; }
        public int SelectedOptionIndex { get; init; }
        public int DialogueCount { get; init; }
        internal IReadOnlyList<ScriptRawLine> RawLines { get; init; } = Array.Empty<ScriptRawLine>();

        public string SelectedLanguageDisplay =>
            SelectedOptionIndex >= 0 && SelectedOptionIndex < Options.Count
                ? Options[SelectedOptionIndex].DisplayName
                : string.Empty;

        public ScriptDocument WithLanguage(int optionIndex)
        {
            return PsbScriptService.BuildDocument(this, optionIndex);
        }
    }

    internal static class PsbScriptService
    {
        public static ScriptDocument Load(string inputPath)
        {
            string? tool = FindTool();
            if (tool == null)
                throw new FileNotFoundException("未找到 textout\\PsbDecompile.exe。");

            string cacheDirectory = Path.Combine(
                AppContext.BaseDirectory, ".scn_cache", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(cacheDirectory);

            try
            {
                string jsonPath = Decompile(tool, inputPath, cacheDirectory);
                return Parse(jsonPath, Path.GetFileName(inputPath));
            }
            finally
            {
                try { Directory.Delete(cacheDirectory, true); } catch { }
            }
        }

        public static string? FindTool()
        {
            try
            {
                string? configured = ToolPaths.ResolvePsbDecompile();
                if (configured != null)
                    return configured;

                foreach (string directory in CandidateDirectories())
                {
                    string path = Path.Combine(directory, "PsbDecompile.exe");
                    if (File.Exists(path))
                        return path;
                }
            }
            catch
            {
                // Fall through to null.
            }

            return null;
        }

        private static IEnumerable<string> CandidateDirectories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string baseDirectory = AppContext.BaseDirectory;

            for (int i = 0; i < 5; i++)
            {
                string root = i == 0
                    ? baseDirectory
                    : Path.GetFullPath(Path.Combine(
                        baseDirectory,
                        string.Join(Path.DirectorySeparatorChar, new string[i].Select(_ => ".."))));

                foreach (string name in new[] { "textout", "TextOut" })
                {
                    string path = Path.Combine(root, name);
                    if (seen.Add(path))
                        yield return path;
                }
            }

            foreach (string name in new[] { "textout", "TextOut" })
            {
                string path = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, name));
                if (seen.Add(path))
                    yield return path;
            }
        }

        private static string Decompile(string toolPath, string inputPath, string outputDirectory)
        {
            string? toolDirectory = Path.GetDirectoryName(toolPath);
            var startInfo = new ProcessStartInfo
            {
                FileName = toolPath,
                Arguments = $"-t Scn -o {Quote(outputDirectory)} {Quote(inputPath)}",
                WorkingDirectory = toolDirectory ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 PsbDecompile.exe。");

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                string message = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                if (message.Length > 600)
                    message = message[^600..];
                throw new InvalidOperationException("剧本反编译失败：\n" + message.Trim());
            }

            string? jsonPath = Directory.EnumerateFiles(outputDirectory, "*.json", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(".resx.json", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => new FileInfo(path).Length)
                .FirstOrDefault();

            if (jsonPath == null)
                throw new InvalidDataException("PsbDecompile 没有生成剧本 JSON 文件。");

            return jsonPath;
        }

        private static ScriptDocument Parse(string jsonPath, string fileName)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(jsonPath));
            JsonElement root = document.RootElement;

            var languages = new List<string>();
            if (root.TryGetProperty("languages", out JsonElement languageElement) &&
                languageElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement language in languageElement.EnumerateArray())
                {
                    string? value = language.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        languages.Add(value);
                }
            }

            var rawLines = new List<ScriptRawLine>();
            int variantCount = 1;

            if (root.TryGetProperty("scenes", out JsonElement scenes) && scenes.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement scene in scenes.EnumerateArray())
                {
                    if (!scene.TryGetProperty("texts", out JsonElement texts) ||
                        texts.ValueKind != JsonValueKind.Array ||
                        texts.GetArrayLength() == 0)
                        continue;

                    string[] titles = ReadVariantStrings(scene, "title");
                    if (titles.Length == 0 && scene.TryGetProperty("label", out JsonElement label))
                        titles = new[] { label.GetString() ?? string.Empty };
                    variantCount = Math.Max(variantCount, titles.Length);

                    if (titles.Any(title => !string.IsNullOrWhiteSpace(title)))
                    {
                        rawLines.Add(new ScriptRawLine
                        {
                            IsSceneHeader = true,
                            Texts = titles
                        });
                    }

                    foreach (JsonElement textEntry in texts.EnumerateArray())
                    {
                        if (textEntry.ValueKind != JsonValueKind.Array || textEntry.GetArrayLength() < 2)
                            continue;

                        // Older PSB scripts store variants at index 1; newer
                        // KiriKiri PSBs (for example SenrenBanka) store them at
                        // index 2 and leave index 1 null.
                        JsonElement variants = textEntry[1];
                        if ((variants.ValueKind != JsonValueKind.Array || variants.GetArrayLength() == 0) &&
                            textEntry.GetArrayLength() > 2)
                            variants = textEntry[2];
                        if (variants.ValueKind != JsonValueKind.Array || variants.GetArrayLength() == 0)
                            continue;

                        var textsForLine = new List<string>();
                        var speakersForLine = new List<string>();
                        foreach (JsonElement variant in variants.EnumerateArray())
                        {
                            if (variant.ValueKind != JsonValueKind.Array || variant.GetArrayLength() < 2)
                            {
                                textsForLine.Add(string.Empty);
                                speakersForLine.Add(string.Empty);
                                continue;
                            }

                            speakersForLine.Add(variant[0].ValueKind == JsonValueKind.String
                                ? variant[0].GetString() ?? string.Empty
                                : string.Empty);
                            textsForLine.Add(variant[1].ValueKind == JsonValueKind.String
                                ? variant[1].GetString() ?? string.Empty
                                : string.Empty);
                        }

                        variantCount = Math.Max(variantCount, textsForLine.Count);
                        string fallbackSpeaker = textEntry[0].ValueKind == JsonValueKind.String
                            ? textEntry[0].GetString() ?? string.Empty
                            : string.Empty;

                        rawLines.Add(new ScriptRawLine
                        {
                            IsSceneHeader = false,
                            Texts = textsForLine.ToArray(),
                            Speakers = speakersForLine.ToArray(),
                            FallbackSpeaker = fallbackSpeaker
                        });
                    }
                }
            }

            // Some KiriKiri scripts (for example SenrenBanka) decompile to
            // scenes[].lines command streams instead of scenes[].texts.
            // Keep the decompiled JSON available in the code view instead of
            // rejecting the whole script.
            var options = BuildLanguageOptions(languages, variantCount, rawLines);
            int autoVariant = DetectAutoVariant(languages, variantCount, rawLines);
            ScriptLanguageOption autoOption = options.FirstOrDefault(option =>
                option.VariantIndex == autoVariant) ?? options[0];
            var allOptions = new List<ScriptLanguageOption>
            {
                new ScriptLanguageOption
                {
                    DisplayName = "自动检测（" + autoOption.DisplayName + "）",
                    Code = "auto",
                    VariantIndex = autoVariant,
                    IsAuto = true
                }
            };
            allOptions.AddRange(options);

            var scriptDocument = new ScriptDocument
            {
                Title = fileName,
                Options = allOptions,
                AutoOptionIndex = 0,
                SelectedOptionIndex = 0,
                RawLines = rawLines
            };
            return BuildDocument(scriptDocument, 0);
        }

        internal static ScriptDocument BuildDocument(ScriptDocument source, int optionIndex)
        {
            if (source.Options.Count == 0)
                optionIndex = 0;
            if (optionIndex < 0 || optionIndex >= source.Options.Count)
                optionIndex = source.AutoOptionIndex;

            ScriptLanguageOption option = source.Options[optionIndex];
            int variantIndex = Math.Max(0, option.VariantIndex);
            var lines = new List<ScriptLine>();
            var plainText = new StringBuilder();
            int dialogueCount = 0;

            foreach (ScriptRawLine raw in source.RawLines)
            {
                string text = GetVariant(raw.Texts, variantIndex);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                if (raw.IsSceneHeader)
                {
                    lines.Add(new ScriptLine { IsSceneHeader = true, Text = text.Trim() });
                    plainText.AppendLine($"【{text.Trim()}】");
                    continue;
                }

                string speaker = GetVariant(raw.Speakers, variantIndex);
                if (string.IsNullOrWhiteSpace(speaker))
                    speaker = raw.FallbackSpeaker;
                speaker = speaker.Trim();
                text = text.Trim();

                lines.Add(new ScriptLine { Speaker = speaker, Text = text });
                dialogueCount++;
                plainText.AppendLine(string.IsNullOrWhiteSpace(speaker) ? text : $"{speaker}：{text}");
            }

            return new ScriptDocument
            {
                Title = source.Title,
                PlainText = plainText.ToString().TrimEnd(),
                Lines = lines,
                Options = source.Options,
                AutoOptionIndex = source.AutoOptionIndex,
                SelectedOptionIndex = optionIndex,
                DialogueCount = dialogueCount,
                RawLines = source.RawLines
            };
        }

        private static List<ScriptLanguageOption> BuildLanguageOptions(
            IReadOnlyList<string> languages, int variantCount, IReadOnlyList<ScriptRawLine> rawLines)
        {
            var options = new List<ScriptLanguageOption>();
            bool hasSourceVariant = languages.Count > 0 && variantCount > languages.Count;

            if (hasSourceVariant)
            {
                options.Add(new ScriptLanguageOption
                {
                    Code = "source",
                    DisplayName = "原文",
                    VariantIndex = 0
                });
            }

            if (languages.Count == 0)
            {
                for (int i = 0; i < variantCount; i++)
                {
                    options.Add(new ScriptLanguageOption
                    {
                        Code = "lang" + i,
                        DisplayName = $"语言 {i + 1}",
                        VariantIndex = i
                    });
                }
            }
            else
            {
                for (int i = 0; i < languages.Count; i++)
                {
                    int variantIndex = hasSourceVariant ? i + 1 : i;
                    if (variantIndex >= variantCount)
                        continue;
                    options.Add(new ScriptLanguageOption
                    {
                        Code = languages[i],
                        DisplayName = GetLanguageName(languages[i]),
                        VariantIndex = variantIndex
                    });
                }

                int start = hasSourceVariant ? languages.Count + 1 : languages.Count;
                for (int i = start; i < variantCount; i++)
                {
                    options.Add(new ScriptLanguageOption
                    {
                        Code = "lang" + i,
                        DisplayName = $"语言 {i + 1}",
                        VariantIndex = i
                    });
                }
            }

            if (options.Count == 0)
            {
                options.Add(new ScriptLanguageOption
                {
                    Code = "default",
                    DisplayName = "默认",
                    VariantIndex = 0
                });
            }

            return options;
        }

        private const string SimplifiedChars =
            "这来说国门时会后里为与从个们来对开关无见现实发觉听让过还进么样经头长问间东车马鸟鱼龙龟点电话读书学习爱恋欢乐忧郁丽严师帅归当应该认识语言词谁请谢礼义艺术药医院场厂广庆庄库页顺须项顾风飞饮饭馆饼养鸡鸭鹅麦黄黑齐齿龄岁万亿币";

        private const string TraditionalChars =
            "這來說國門時會後裡為與從個們來對開關無見現實發覺聽讓過還進麼樣經頭長問間東車馬鳥魚龍龜點電話讀書學習愛戀歡樂憂鬱麗嚴師帥歸當應該認識語言詞誰請謝禮義藝術藥醫院場廠廣慶莊庫頁順須項顧風飛飲飯館餅養雞鴨鵝麥黃黑齊齒齡歲萬億幣";

        private static int DetectAutoVariant(
            IReadOnlyList<string> languages, int variantCount, IReadOnlyList<ScriptRawLine> rawLines)
        {
            // Respect the language declaration order for Chinese variants.  A
            // Traditional-Chinese-first game must not be forced to Simplified
            // just because "cn" is normally preferred.
            for (int i = 0; i < languages.Count; i++)
            {
                string code = languages[i].Trim();
                if (!IsChineseLanguage(code) || IsAmbiguousChinese(code))
                    continue;

                return variantCount > languages.Count ? i + 1 : i;
            }

            // A generic "zh" tag is not enough to distinguish Simplified from
            // Traditional; let the text heuristic decide below.

            // Then Japanese / English tags.
            for (int i = 0; i < languages.Count; i++)
            {
                string code = languages[i];
                if (ContainsAny(code, "ja", "jp", "jpn", "日本語") ||
                    ContainsAny(code, "en", "eng", "english"))
                    return variantCount > languages.Count ? i + 1 : i;
            }

            // No useful tags: detect by text.  Traditional and Simplified
            // differ by specific characters; count both instead of treating
            // every Han character as the same language.
            int bestVariant = 0;
            double bestScore = double.MinValue;
            for (int i = 0; i < variantCount; i++)
            {
                var sample = new StringBuilder();
                foreach (ScriptRawLine line in rawLines.Where(item => !item.IsSceneHeader).Take(100))
                    sample.Append(GetVariant(line.Texts, i));

                string text = sample.ToString();
                int kana = text.Count(ch => ch >= '\u3040' && ch <= '\u30FF');
                int han = text.Count(ch => ch >= '\u4E00' && ch <= '\u9FFF');
                int simplified = text.Count(ch => SimplifiedChars.Contains(ch));
                int traditional = text.Count(ch => TraditionalChars.Contains(ch));
                double score = han * 0.5 + simplified * 4.0 - traditional * 4.0 - kana * 3.0;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestVariant = i;
                }
            }
            return bestVariant;
        }

        private static bool IsChineseLanguage(string code)
        {
            return ContainsAny(code, "cn", "tw", "zh", "chs", "cht", "hans", "hant",
                "sc", "tc", "简体", "繁体", "繁體", "中文");
        }

        private static bool IsAmbiguousChinese(string code)
        {
            string normalized = code.Trim().ToLowerInvariant();
            return normalized is "zh" or "chi" or "zho" or "中文";
        }

        private static bool ContainsAny(string value, params string[] terms)
        {
            foreach (string term in terms)
            {
                if (value.Contains(term, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string GetLanguageName(string code)
        {
            string normalized = code.Trim().ToLowerInvariant();
            if (normalized is "cn" or "zh" or "zh-cn" or "zh-hans" or "chs" or "sc")
                return "简体中文";
            if (normalized is "tw" or "zh-tw" or "zh-hant" or "cht" or "tc")
                return "繁体中文";
            if (normalized is "ja" or "jp" or "jpn")
                return "日本語";
            if (normalized is "en" or "eng")
                return "English";
            return code;
        }

        private static string GetVariant(string[] values, int index)
        {
            if (values.Length == 0)
                return string.Empty;
            if (index >= 0 && index < values.Length && !string.IsNullOrWhiteSpace(values[index]))
                return values[index];
            return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        }

        private static string[] ReadVariantStrings(JsonElement scene, string propertyName)
        {
            if (!scene.TryGetProperty(propertyName, out JsonElement value))
                return Array.Empty<string>();
            if (value.ValueKind == JsonValueKind.String)
                return new[] { value.GetString() ?? string.Empty };
            if (value.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();

            var result = new List<string>();
            foreach (JsonElement item in value.EnumerateArray())
                result.Add(item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty);
            return result.ToArray();
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
