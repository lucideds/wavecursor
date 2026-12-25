using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace WaveCursor.Tests
{
    /// <summary>The settings page is served from resources inside the exe; every file it asks for must be there.</summary>
    public class WebPageTests
    {
        static readonly Assembly App = typeof(WebSettingsForm).Assembly;

        static string Read(string name)
        {
            using (Stream s = App.GetManifestResourceStream(name))
            {
                Assert.NotNull(s);
                using (var r = new StreamReader(s)) return r.ReadToEnd();
            }
        }

        [Fact]
        public void EveryReferencedFileIsEmbedded()
        {
            string[] names = App.GetManifestResourceNames();
            string page = Read("web/editor.html") + Read("web/editor.css") + Read("web/editor.js");
            var refs = Regex.Matches(page, @"(?:href=""|src=""|url\(|load\(')([\w./-]+\.(?:css|js|woff2|svg))")
                .Cast<Match>().Select(m => "web/" + m.Groups[1].Value).Distinct().ToArray();
            Assert.Contains("web/editor.css", refs);
            Assert.Contains("web/manrope.woff2", refs);
            Assert.Contains("web/assets/cursor.svg", refs);
            foreach (string r in refs) Assert.Contains(r, names);
        }

        /// <summary>With two, the script finds only the first, so one button gets the other's action.</summary>
        [Fact]
        public void IdsAreUnique()
        {
            string[] ids = Regex.Matches(Read("web/editor.html"), @"\sid=""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
            Assert.NotEmpty(ids);
            Assert.Empty(ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key));
        }

        /// <summary>The script looks elements up by id, and a missing one stops everything after it.</summary>
        [Fact]
        public void EveryIdTheScriptUsesExists()
        {
            string html = Read("web/editor.html"), js = Read("web/editor.js");
            string[] used = Regex.Matches(js, @"(?:byId\('|'#)(cursor\w+)'").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToArray();
            Assert.True(used.Length > 40);
            foreach (string id in used) Assert.Contains("id=\"" + id + "\"", html);
        }

        [Fact]
        public void PageKeepsTheStrictContentSecurityPolicy()
        {
            Assert.Contains("default-src 'self'", Read("web/editor.html"));
            Assert.DoesNotContain("http://", Read("web/editor.js"));
        }

        /// <summary>
        /// Animations of the page itself take their times from variables, which reduced motion shortens to nothing. The
        /// cursor preview's are fixed, because it must look like the real pointer whatever Windows is set to.
        /// </summary>
        [Fact]
        public void ReducedMotionStopsThePageButNotThePreview()
        {
            string css = Regex.Replace(Read("web/editor.css"), @"/\*.*?\*/", "", RegexOptions.Singleline).Replace("\r", "");
            Assert.Contains("@media (prefers-reduced-motion:reduce){:root{--fast:1ms;--normal:1ms;--slow:1ms}}", css);
            var preview = new Regex(@"\.(wave(Press|Trail|Ripple)|tryCursor)");
            int page = 0, fixedTimes = 0;
            foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
            {
                foreach (Match m in Regex.Matches(rule.Groups[2].Value, @"(?:transition|animation)(?:-duration)?:([^;]+)"))
                {
                    if (preview.IsMatch(rule.Groups[1].Value)) { fixedTimes++; Assert.DoesNotContain("var(--", m.Value); }
                    else { page++; Assert.DoesNotMatch(@"[\d.]m?s\b", m.Value); Assert.Contains("var(--", m.Value); }
                }
            }
            Assert.True(page > 10);
            Assert.Equal(2, fixedTimes);   // the size while pressed and the pulse
        }

        [Fact]
        public void RainbowShowsMostOfTheWheelBeforeTheTrailFades()
        {
            Assert.Equal(0, CursorTrail.RainbowTurn(1));      // starts at the cursor's own colour
            Assert.Equal(15, CursorTrail.RainbowTurn(31 / 32.0));
            Assert.InRange(CursorTrail.RainbowTurn(.4), 280, 360);
            Assert.Contains("Math.round((1-level/LEVELS)*480)", Read("web/editor.js")); // the preview turns the same way
        }
    }
}
