using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class WakePhrase
{
    internal static readonly WakePhrase None = new WakePhrase("", "");
    internal readonly string Text;
    internal readonly string Keyword;

    private WakePhrase(string text, string keyword)
    {
        Text = text;
        Keyword = keyword;
    }

    internal static WakePhrase Parse(string text)
    {
        text = Regex.Replace(text.Trim(), @"\s+", " ");
        if (text.Length == 0) return None;
        if (text.Length > 32 || !Regex.IsMatch(text, @"^[A-Za-z \u3400-\u9fff]+$"))
            throw new ArgumentException("请输入 32 个字符以内的汉字、英文字母或空格。");
        if (text.Equals("Codex", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Codex 已经启用，请换一个额外的唤醒词。");
        if (text.Replace(" ", "").Equals("Skydive", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Skydive 是独立唤醒词，请换一个额外的唤醒词。");

        // Only phones from the local dictionaries can reach the native recognizer.
        var sounds = new List<string>();
        foreach (Match part in Regex.Matches(text, @"[A-Za-z]+|[\u3400-\u9fff]+")) {
            string word = part.Value;
            if (word[0] < 128) {
                string english = word.ToUpperInvariant();
                if (english == "CODEX") { sounds.Add("K OW1 D EH1 K S"); continue; }
                string prefix = english + " ";
                string found = null;
                foreach (string line in File.ReadLines("en.phone"))
                    if (line.StartsWith(prefix, StringComparison.Ordinal)) {
                        found = line.Substring(prefix.Length).Trim(); break;
                    }
                if (found == null) throw new ArgumentException("词典中没有 “" + word + "”，请换个词或用中文谐音。");
                sounds.Add(found);
            } else {
                // Match the longest known phrase first to handle polyphonic characters.
                var relevant = new Dictionary<string, string>();
                foreach (string line in File.ReadLines("zh.phone")) {
                    if (line.Length == 0 || word.IndexOf(line[0]) == -1) continue;
                    int space = line.IndexOf(' ');
                    if (space > 0 && space <= word.Length)
                        relevant[line.Substring(0, space)] = line.Substring(space + 1);
                }
                for (int i = 0; i < word.Length;) {
                    int length = word.Length - i;
                    string phones = null;
                    while (length > 0 && !relevant.TryGetValue(word.Substring(i, length), out phones)) length--;
                    if (length == 0) throw new ArgumentException("无法确定 “" + word[i] + "” 的读音，请换个字。");
                    sounds.Add(phones);
                    i += length;
                }
            }
        }
        string phonetic = String.Join(" ", sounds);
        var tokens = new HashSet<string>();
        foreach (var line in File.ReadLines("tokens.txt")) tokens.Add(line.Split(' ')[0]);
        string[] units = phonetic.Split(' ');
        if (units.Length < 3 || units.Length > 32)
            throw new ArgumentException("唤醒词过短或过长，建议使用 3 到 6 个汉字或简短英文。");
        foreach (string unit in units)
            if (!tokens.Contains(unit)) throw new ArgumentException("有个读音不在模型词表里，请换个词。");
        return new WakePhrase(text, phonetic + " @Custom");
    }

    internal static WakePhrase Load(string path)
    {
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : None;
    }

    internal void Save(string path)
    {
        SaveText(path, Text);
    }

    internal static void SaveText(string path, string text)
    {
        if (String.IsNullOrEmpty(text)) { File.Delete(path); return; }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        } finally { File.Delete(temp); }
    }
}
