using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

// Convert the two pypinyin data files to the model's initial + final format.
// This runs only at build time. No Python installation is required.
internal static class BuildLexicon
{
    static string Phones(string syllable)
    {
        if (syllable.Length == 0) return "";
        if (syllable.Length > 2 && "zcs".IndexOf(syllable[0]) >= 0 && syllable[1] == 'h')
            return syllable.Insert(2, " ");
        if (syllable.Length > 1 && "bpmfdtnlgkhjqxrzcswy".IndexOf(syllable[0]) >= 0)
            return syllable.Insert(1, " ");
        return syllable;
    }

    static void Main(string[] args)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 8000000 };
        var chars = json.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[0]));
        var phrases = json.Deserialize<Dictionary<string, string[][]>>(File.ReadAllText(args[1]));
        using (var file = new StreamWriter(args[2], false, new UTF8Encoding(false))) {
            foreach (var entry in chars) {
                int code = Int32.Parse(entry.Key);
                if (code <= Char.MaxValue)
                    file.WriteLine((char)code + " " + Phones(entry.Value.Split(',')[0]));
            }
            foreach (var entry in phrases) {
                if (entry.Key.Length != entry.Value.Length || entry.Key.Contains(" ")) continue;
                var sounds = Array.ConvertAll(entry.Value, group => Phones(group[0]));
                file.WriteLine(entry.Key + " " + String.Join(" ", sounds));
            }
        }
    }
}
