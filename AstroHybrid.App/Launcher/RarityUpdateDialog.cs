using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AstroHybrid.App.Launcher
{
    // Updates Build\trophy-rarity.json from PSNProfiles' Astro Bot trophy list. PSNProfiles answers only a real
    // browser that passes its security check, so the page loads in a visible Edge WebView2 window: when the site
    // asks for a check, the player completes it there. Each trophy row holds both rates: the official PSN earned
    // rate (first percentage) and the share of PSNProfiles users (second).
    public sealed class RarityUpdateDialog : Form
    {
        public const string PageUrl = "https://psnprofiles.com/trophies/29085-astro-bot?order=rarity";

        private const string ReadScript = @"(() => {
  const rows = [...document.querySelectorAll('table.zebra tr')].filter(t => t.querySelector('a.title'));
  const out = {};
  for (const tr of rows) {
    const href = tr.querySelector('a.title').getAttribute('href') || '';
    const id = parseInt(href.split('/').pop(), 10) - 1;
    const rates = [...tr.querySelectorAll('.typo-top')].map(e => e.textContent.trim()).filter(x => /%$/.test(x)).map(parseFloat);
    if (id >= 0 && rates.length >= 2) out[id] = { psn: rates[0], psnp: rates[1] };
  }
  return JSON.stringify({ count: rows.length, trophies: out });
})()";

        private readonly string _target;
        private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
        private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
        private readonly Timer _poll = new() { Interval = 1500 };
        private readonly DateTime _started = DateTime.Now;
        private bool _done;

        public int Updated { get; private set; }

        public RarityUpdateDialog(string targetFile)
        {
            _target = targetFile;
            Text = "Astro Bot - Updating trophy rarity from PSNProfiles";
            StartPosition = FormStartPosition.CenterParent;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(1000, 680);
            Controls.Add(_web);
            Controls.Add(_status);
            _status.Text = "Loading PSNProfiles... If the site shows a security check, complete it in this window.";
            _poll.Tick += async (s, e) => await PollAsync();
            Shown += async (s, e) => await StartAsync();
            FormClosed += (s, e) => _poll.Stop();
        }

        private async Task StartAsync()
        {
            try
            {
                var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstroHybrid", "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, data);
                await _web.EnsureCoreWebView2Async(env);
                _web.CoreWebView2.Navigate(PageUrl);
                _poll.Start();
            }
            catch (Exception ex)
            {
                _status.Text = "Could not start the browser (Microsoft Edge WebView2 runtime): " + ex.Message;
            }
        }

        // Reads the table once the trophy list is on the page; a security check page has no table, so this keeps
        // polling until the player is through it (or closes the window).
        private async Task PollAsync()
        {
            if (_done || _web.CoreWebView2 == null) return;
            _poll.Stop();
            try
            {
                var raw = await _web.CoreWebView2.ExecuteScriptAsync(ReadScript);
                var json = JsonSerializer.Deserialize<string>(raw);
                if (json != null)
                {
                    using var doc = JsonDocument.Parse(json);
                    var trophies = doc.RootElement.GetProperty("trophies");
                    int count = 0;
                    foreach (var _ in trophies.EnumerateObject()) count++;
                    if (count > 0 && count == doc.RootElement.GetProperty("count").GetInt32())
                    {
                        Save(trophies);
                        Updated = count;
                        _done = true;
                        _status.Text = $"Updated the rarity of {count} trophies.";
                        await Task.Delay(800);
                        DialogResult = DialogResult.OK;
                        Close();
                        return;
                    }
                }
                if ((DateTime.Now - _started).TotalSeconds > 20)
                    _status.Text = "Waiting for the trophy list... complete the security check in this window if it shows one.";
            }
            catch (Exception ex)
            {
                _status.Text = "Waiting for the trophy list... (" + ex.Message + ")";
            }
            if (!_done && !IsDisposed) _poll.Start();
        }

        private void Save(JsonElement trophies)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_target)!);
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("source", PageUrl);
                w.WriteString("retrieved", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                w.WriteString("note", "psn = official PSN earned rate, psnp = share of PSNProfiles users; keys are PS5 trophy ids");
                w.WritePropertyName("trophies");
                trophies.WriteTo(w);
                w.WriteEndObject();
            }
            var temp = _target + ".tmp";
            File.WriteAllBytes(temp, stream.ToArray());
            if (File.Exists(_target)) File.Delete(_target);
            File.Move(temp, _target);
        }
    }
}
