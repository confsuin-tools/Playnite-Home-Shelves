using System;
using System.Linq;
using System.Text;

namespace HomeShelves
{
    // Ranks a name against a query: exact, starts with, a word starts with, initials, contains.
    // Lower is better; null means no match.
    internal static class Search
    {
        public static int? Score(string name, string query)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            var n = Normalize(name);
            var q = Normalize(query);
            if (q.Length == 0)
                return null;

            if (n == q) return 0;
            if (n.StartsWith(q)) return 1;

            var words = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Any(w => w.StartsWith(q))) return 2;
            if (Initials(words).StartsWith(q.Replace(" ", ""))) return 3;
            if (n.Contains(q)) return 4;
            if (n.Replace(" ", "").Contains(q.Replace(" ", ""))) return 5;
            return null;
        }

        // "Baldur's Gate 3" -> "bg3": first letter of each word, numbers kept whole.
        private static string Initials(string[] words)
        {
            var sb = new StringBuilder();
            foreach (var w in words)
                sb.Append(char.IsDigit(w[0]) ? w : w.Substring(0, 1));
            return sb.ToString();
        }

        // Lower case, apostrophes dropped, other punctuation turned into spaces.
        private static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var c in s.ToLowerInvariant())
            {
                if (c == '\'' || c == '’') continue;
                sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
            }
            return string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
