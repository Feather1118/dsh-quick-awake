using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace QuickAwakeHelper
{
    // Session identifiers are never used as path components. No plaintext fallback.
    internal sealed class SessionVault
    {
        private readonly string root;
        public SessionVault(string directory) { root = directory; }

        private string Name(string id, bool reply)
        {
            using (var sha = SHA256.Create())
            {
                string key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "");
                return Path.Combine(root, key + (reply ? ".reply" : ".draft"));
            }
        }

        public string Load(string id, bool reply)
        {
            if (String.IsNullOrEmpty(id)) return "";
            string file = Name(id, reply);
            if (!File.Exists(file)) return "";
            if (new FileInfo(file).Length > 512 * 1024) throw new InvalidDataException();
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(file),
                Encoding.UTF8.GetBytes(Path.GetFileName(file)), DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }

        public void Save(string id, bool reply, string text)
        {
            if (String.IsNullOrEmpty(id)) return;
            string file = Name(id, reply);
            if (String.IsNullOrEmpty(text)) { if (File.Exists(file)) File.Delete(file); return; }
            Directory.CreateDirectory(root);
            byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(text),
                Encoding.UTF8.GetBytes(Path.GetFileName(file)), DataProtectionScope.CurrentUser);
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public void Clear(bool replies)
        {
            if (!Directory.Exists(root)) return;
            foreach (string path in Directory.GetFiles(root, replies ? "*.reply" : "*.draft"))
                if (Path.GetFileNameWithoutExtension(path).Length == 64) File.Delete(path);
        }
    }

    internal sealed partial class QuickForm
    {
        private readonly Timer draftTimer = new Timer { Interval = 500 };
        private readonly Timer pulse = new Timer { Interval = 100 };
        private readonly Dictionary<string,string> drafts = new Dictionary<string,string>();
        private readonly Dictionary<string,string> images = new Dictionary<string,string>();
        private readonly Dictionary<string,string> lastReplies = new Dictionary<string,string>();
        private readonly List<NotifyIcon> balloons = new List<NotifyIcon>();
        private SessionVault vault;
        private bool saveDrafts = true, saveReplies, hideSent, notify, restoring, dirty;
        private string draftKey = "", seenRequest;
        private bool unread;
        private readonly HashSet<string> delivered = new HashSet<string>();

        private void SetupMemory(ContextMenuStrip menu)
        {
            vault = new SessionVault(Path.Combine(Path.GetDirectoryName(preferences), "sessions"));
            draftTimer.Tick += delegate { FlushDraft(); };
            pulse.Tick += delegate { tab.Phase += .42; tab.Invalidate(); };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("加密保存文字草稿", null, delegate {
                saveDrafts = !saveDrafts;
                if (!saveDrafts) ClearFiles(false);
                else { dirty = true; FlushDraft(); }
                SaveWindow();
            }) { Checked = saveDrafts, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("加密保存上次回复", null, delegate {
                saveReplies = !saveReplies;
                if (!saveReplies) { lastReplies.Clear(); ClearFiles(true); }
                else if (activeSessionId != null && replyStatus == "done") StoreReply(activeSessionId, replyText);
                SaveWindow();
            }) { Checked = saveReplies, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("发送成功后收起", null, delegate {
                hideSent = !hideSent; SaveWindow();
            }) { Checked = hideSent, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("回复时通知", null, delegate {
                notify = !notify; if (!notify) ClearBalloons(); SaveWindow();
            }) { Checked = notify, CheckOnClick = true });
            Activated += delegate { unread = false; RefreshSignal(); };
            Disposed += delegate { draftTimer.Dispose(); pulse.Dispose(); ClearBalloons(); };
        }

        private void MemoryError()
        {
            errorMessage = "本地加密存储不可用，请在退出前备份草稿。";
            errorRetry = false;
            Relayout(); Invalidate();
        }

        private void ClearFiles(bool replies)
        {
            try { vault.Clear(replies); } catch (Exception) { MemoryError(); }
        }

        private string ReadSaved(string id, bool reply)
        {
            try { return vault.Load(id, reply); }
            catch (Exception) { MemoryError(); return ""; }
        }

        private void WriteSaved(string id, bool reply, string text)
        {
            try { vault.Save(id, reply, text); }
            catch (Exception) { MemoryError(); }
        }

        private void QueueDraft()
        {
            if (restoring) return;
            dirty = true;
            draftTimer.Stop();
            draftTimer.Start();
        }

        public void FlushDraft()
        {
            draftTimer.Stop();
            if (!dirty || restoring) return;
            dirty = false;
            drafts[draftKey] = input.Text;
            if (saveDrafts) WriteSaved(draftKey, false, input.Text);
        }

        private void SwitchDraft(string sessionId)
        {
            string key = sessionId ?? "";
            if (key == draftKey) return;
            FlushDraft();
            if (png != null) images[draftKey] = png;
            else images.Remove(draftKey);
            string text;
            if (!drafts.TryGetValue(key, out text)) text = saveDrafts ? ReadSaved(key, false) : "";
            string image;
            images.TryGetValue(key, out image);
            // Transfer a new, unaddressed draft only to an empty destination.
            bool transfer = draftKey == "" && text.Length == 0 && image == null && (input.TextLength > 0 || png != null);
            if (transfer)
            {
                text = input.Text;
                image = png;
                drafts.Remove(""); images.Remove("");
            }
            draftKey = key;
            restoring = true;
            try
            {
                png = image;
                input.Text = text;
                input.SelectionStart = input.TextLength;
                input.ClearUndo();
                errorMessage = null; errorRetry = false;
            }
            finally { restoring = false; }
            if (transfer) QueueDraft();
            seenRequest = null;
            unread = false;
            if (saveReplies && key != "" && !lastReplies.ContainsKey(key))
                lastReplies[key] = ReadSaved(key, true);
        }

        private void AcceptedDraft(string id)
        {
            drafts[id] = "";
            images.Remove(id);
            if (saveDrafts) WriteSaved(id, false, "");
            if (id != draftKey) return;
            draftTimer.Stop(); dirty = false; restoring = true;
            try { png = null; input.Clear(); input.ClearUndo(); }
            finally { restoring = false; }
        }

        private void StoreReply(string id, string text)
        {
            if (!saveReplies || String.IsNullOrEmpty(id) || String.IsNullOrEmpty(text)) return;
            string existing;
            if (lastReplies.TryGetValue(id, out existing) && existing == text) return;
            lastReplies[id] = text;
            WriteSaved(id, true, text);
        }

        private void RefreshSignal()
        {
            tab.Signal = replyStatus == "thinking" || replyStatus == "streaming" ? "busy" :
                replyStatus == "notice" ? "notice" : replyStatus == "error" ? "error" : unread ? "done" : "";
            pulse.Enabled = tab.Visible && tab.Signal == "busy";
            if (tab.Visible) tab.Invalidate();
        }

        private void ClearBalloons()
        {
            foreach (var icon in balloons) icon.Dispose();
            balloons.Clear();
        }

        private void Recall(NotifyIcon icon, string balloonSession, string balloonRequest)
        {
            if (!balloons.Remove(icon)) return;
            icon.Dispose();
            var args = new Dictionary<string,object> { { "sessionId", balloonSession }, { "requestId", balloonRequest } };
            SendHostRequest("recall", args, delegate(Dictionary<string, object> result) {
                if (ResponseOk(result)) ApplyState(Bridge.GetObject(result, "value"));
                ShowQuick();
                if (!ResponseOk(result)) { errorMessage = ResponseError(result); Relayout(); Invalidate(); }
            });
        }

        private void Completion(Dictionary<string,object> reply)
        {
            if (reply == null) return;
            string id = Bridge.GetString(reply, "sessionId");
            string request = Bridge.GetString(reply, "requestId");
            string status = Bridge.GetString(reply, "status");
            if (String.IsNullOrEmpty(id) || String.IsNullOrEmpty(request) || !delivered.Add(request)) return;
            if (delivered.Count > 128) { delivered.Clear(); delivered.Add(request); }
            if (status == "done") StoreReply(id, Bridge.GetString(reply,"text"));
            if (!notify) return;
            // Bind each Shell callback to the exact request, even if the next one finishes first.
            if (balloons.Count >= 4) { balloons[0].Dispose(); balloons.RemoveAt(0); }
            var tray = new NotifyIcon();
            balloons.Add(tray);
            tray.Icon = SystemIcons.Information;
            tray.Text = "Quick Awake";
            tray.BalloonTipClicked += delegate { Recall(tray, id, request); };
            tray.MouseClick += delegate(object sender, MouseEventArgs args) {
                if (args.Button == MouseButtons.Left) Recall(tray, id, request);
            };
            try
            {
                tray.Visible = true;
                string label = status == "done" ? "回复已完成" : status == "error" ? "请求未完成" : "请在 DSH 查看会话";
                tray.ShowBalloonTip(6000, "Quick Awake", label + "，点击打开小窗。", ToolTipIcon.Info);
            }
            catch (Exception) { balloons.Remove(tray); tray.Dispose(); }
        }
    }
}
