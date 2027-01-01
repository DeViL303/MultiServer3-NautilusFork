using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Nautilus2027
{
    /// <summary>Comma separated files: values with a comma, quote, line break or outer space go in quotes, and quotes inside are doubled.</summary>
    internal static class Csv
    {
        public static void WriteRow(TextWriter writer, IEnumerable<object> values) => writer.Write(string.Join(",", values.Select(Field)) + "\r\n");

        private static string Field(object value)
        {
            string s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            bool quotes = s.Length > 0 && (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 || s[0] == ' ' || s[^1] == ' ');
            return quotes ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>The rows after the first, each by the column names in the first.</summary>
        public static List<Dictionary<string, string>> Read(string path)
        {
            var rows = Rows(File.ReadAllText(path));
            return rows.Skip(1).Select(r => rows[0].Zip(r).GroupBy(p => p.First).ToDictionary(g => g.Key, g => g.First().Second)).ToList();
        }

        private static List<List<string>> Rows(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            void EndRow()
            {
                if (row.Count == 0 && field.Length == 0) return;     // an empty line
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = new List<string>();
            }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c != '"') field.Append(c);
                    else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r' || c == '\n') EndRow();
                else field.Append(c);
            }
            EndRow();
            return rows;
        }
    }
}
