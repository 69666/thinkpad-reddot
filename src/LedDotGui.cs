// LedDotGui.exe - tiny control panel for the ThinkPad lid "red dot" LED.
//
//  * Buttons: turn the dot Off / On / Blink right now (via WinRing0 + EC).
//  * "At Windows startup"      -> scheduled task with Boot + Logon triggers.
//  * "After sleep / hibernate" -> scheduled task with a resume trigger.
//  * Language switch: English / Russian, remembered in HKCU.
//
// The scheduled task runs LedDot.exe (headless) as the current user via S4U
// with HighestAvailable. Requires admin (manifest asks for elevation) to load
// the driver and to register the task.
//
// NOTE: this file is UTF-8 with BOM (it contains Cyrillic strings).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class MainForm : Form
{
    // ---------- WinRing0 / EC ----------
    [DllImport("WinRing0x64.dll")] static extern uint InitializeOls();
    [DllImport("WinRing0x64.dll")] static extern void DeinitializeOls();
    [DllImport("WinRing0x64.dll")] static extern byte ReadIoPortByte(ushort port);
    [DllImport("WinRing0x64.dll")] static extern void WriteIoPortByte(ushort port, byte value);

    const ushort EC_DATAPORT = 0x62, EC_CTRLPORT = 0x66;
    const byte EC_WRITE = 0x81, EC_IBF = 0x02, EC_OBF = 0x01;
    const byte TP_LED_OFFSET = 0x0C, LED_REDDOT = 0x0A;

    const string TaskName = "ThinkPad Red Dot Off";
    const string RegPath = @"Software\ThinkPadRedDot";

    readonly string _dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    string ExePath { get { return Path.Combine(_dir, "LedDot.exe"); } }

    // ================= i18n =================
    static bool _ru;
    static readonly Dictionary<string, string[]> S = new Dictionary<string, string[]>
    {
        { "title",     new[]{ "ThinkPad Red Dot",        "ThinkPad — красная точка" } },
        { "head",      new[]{ "Red dot on the lid logo", "Красная точка на крышке" } },
        { "grpNow",    new[]{ "Now",                     "Сейчас" } },
        { "btnOff",    new[]{ "Turn off",                "Погасить" } },
        { "btnOn",     new[]{ "Turn on",                 "Включить" } },
        { "btnBlink",  new[]{ "Blink",                   "Мигание" } },
        { "grpAuto",   new[]{ "Turn off automatically",  "Гасить автоматически" } },
        { "chkBoot",   new[]{ "At Windows startup",      "При старте Windows" } },
        { "chkWake",   new[]{ "After sleep / hibernate", "После сна / гибернации" } },
        { "ready",     new[]{ "Ready. Use the buttons, or enable auto-off.",
                             "Готово. Жми кнопки или включи автогашение." } },
        { "stOff",     new[]{ "Red dot: off",            "Точка: погашена" } },
        { "stOn",      new[]{ "Red dot: on",             "Точка: включена" } },
        { "stBlink",   new[]{ "Red dot: blinking",       "Точка: мигает" } },
        { "errDrv",    new[]{ "Error: WinRing0 driver failed to load (run as admin; keep the .dll/.sys next to the exe).",
                             "Ошибка: драйвер WinRing0 не загрузился (нужен админ; .dll/.sys рядом с exe)." } },
        { "errBusy",   new[]{ "Error: embedded controller busy, try again.",
                             "Ошибка: контроллер занят, попробуй ещё раз." } },
        { "saved",     new[]{ "Saved.",                  "Сохранено." } },
        { "pStart",    new[]{ "startup",                 "старт" } },
        { "pWake",     new[]{ "wake",                    "сон" } },
        { "removed",   new[]{ "Auto-off disabled (scheduled task removed).",
                             "Автогашение выключено (задача удалена)." } },
        { "notKept",   new[]{ "Warning: task did not persist (a policy/agent may be removing it).",
                             "Внимание: задача не сохранилась (возможно, её удаляет политика/агент)." } },
        { "noFiles",   new[]{ "Warning: LedDot.exe / WinRing0x64.dll not found next to this app.",
                             "Внимание: рядом нет LedDot.exe / WinRing0x64.dll." } },
    };
    static string T(string k) { return S[k][_ru ? 1 : 0]; }

    static void LoadLang()
    {
        object v = null;
        try { using (var k = Registry.CurrentUser.OpenSubKey(RegPath)) if (k != null) v = k.GetValue("Lang"); }
        catch { }
        if (v is string) _ru = ((string)v).Equals("ru", StringComparison.OrdinalIgnoreCase);
        else _ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
    }

    static void SaveLang()
    {
        try { using (var k = Registry.CurrentUser.CreateSubKey(RegPath)) if (k != null) k.SetValue("Lang", _ru ? "ru" : "en"); }
        catch { }
    }

    // ================= state =================
    CheckBox _chkAuto, _chkWake;
    Label _state, _head;
    GroupBox _gNow, _gAuto;
    Button _bOff, _bOn, _bBlink;
    ComboBox _lang;
    bool _loading = true;
    string _stKey = "ready";
    string _stExtra = "";

    // ================= EC =================
    static bool WaitClear(byte mask, int ms = 1000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if ((ReadIoPortByte(EC_CTRLPORT) & mask) == 0) return true;
            System.Threading.Thread.Sleep(1);
        }
        return false;
    }

    static bool WriteEC(byte offset, byte data)
    {
        if (!WaitClear((byte)(EC_IBF | EC_OBF))) return false;
        WriteIoPortByte(EC_CTRLPORT, EC_WRITE);
        if (!WaitClear(EC_IBF)) return false;
        WriteIoPortByte(EC_DATAPORT, offset);
        if (!WaitClear(EC_IBF)) return false;
        WriteIoPortByte(EC_DATAPORT, data);
        return WaitClear(EC_IBF);
    }

    void SetLed(byte state, string statusKey)
    {
        if (InitializeOls() == 0) { SetStatus("errDrv"); return; }
        try
        {
            bool ok = WriteEC(TP_LED_OFFSET, (byte)(state | LED_REDDOT));
            SetStatus(ok ? statusKey : "errBusy");
        }
        finally { DeinitializeOls(); }
    }

    // ============ scheduled task ============
    static string Esc(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }

    const string WakeTrigger =
        "<EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id=\"0\" Path=\"System\"&gt;" +
        "&lt;Select Path=\"System\"&gt;*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=107 or EventID=507)]]&lt;/Select&gt;" +
        "&lt;Select Path=\"System\"&gt;*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and (EventID=1)]]&lt;/Select&gt;" +
        "&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>";

    string BuildXml(bool autostart, bool wake)
    {
        var trig = new StringBuilder();
        if (autostart)
        {
            trig.Append("<BootTrigger><Enabled>true</Enabled></BootTrigger>");
            trig.Append("<LogonTrigger><Enabled>true</Enabled></LogonTrigger>");
        }
        if (wake) trig.Append(WakeTrigger);

        string sid = WindowsIdentity.GetCurrent().User.Value;
        return
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>Turns off the ThinkPad lid red dot LED.</Description></RegistrationInfo>\r\n" +
"  <Triggers>" + trig + "</Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId>" +
"<LogonType>S4U</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
"  <Settings>" +
"<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
"<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
"<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
"<StartWhenAvailable>true</StartWhenAvailable>" +
"<AllowHardTerminate>true</AllowHardTerminate>" +
"<Enabled>true</Enabled>" +
"<ExecutionTimeLimit>PT1M</ExecutionTimeLimit>" +
"</Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec>" +
"<Command>" + Esc(ExePath) + "</Command><Arguments>off</Arguments>" +
"<WorkingDirectory>" + Esc(_dir) + "</WorkingDirectory></Exec></Actions>\r\n" +
"</Task>\r\n";
    }

    static int Run(string exe, string args, out string outp)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true
        };
        using (var p = Process.Start(psi))
        {
            p.StandardInput.Close();
            outp = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    void ReadTaskState(out bool autostart, out bool wake)
    {
        autostart = wake = false;
        string x;
        if (Run("schtasks.exe", "/Query /TN \"" + TaskName + "\" /XML", out x) != 0) return;
        autostart = x.Contains("<BootTrigger") || x.Contains("<LogonTrigger");
        wake = x.Contains("Power-Troubleshooter") || x.Contains("Kernel-Power");
    }

    void ApplyTask()
    {
        bool a = _chkAuto.Checked, w = _chkWake.Checked;
        string dummy;
        if (!a && !w)
        {
            Run("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out dummy);
            SetStatus("removed");
            return;
        }
        string tmp = Path.Combine(Path.GetTempPath(), "reddot_task.xml");
        File.WriteAllText(tmp, BuildXml(a, w), new UnicodeEncoding(false, true));
        Run("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", out dummy);
        try { File.Delete(tmp); } catch { }

        string chk;
        if (Run("schtasks.exe", "/Query /TN \"" + TaskName + "\"", out chk) == 0)
            SetStatus("saved", (a ? "start" : "") + (w ? "|wake" : ""));
        else
            SetStatus("notKept");
    }

    // ================= UI =================
    void SetStatus(string key, string extra = "")
    {
        _stKey = key; _stExtra = extra;
        RenderStatus();
    }

    void RenderStatus()
    {
        if (_state == null) return;
        string s = T(_stKey);
        if (_stKey == "saved")
        {
            if (_stExtra.Contains("start")) s += "  " + T("pStart");
            if (_stExtra.Contains("wake")) s += "  " + T("pWake");
        }
        _state.ForeColor = (_stKey.StartsWith("err") || _stKey == "notKept" || _stKey == "noFiles")
            ? Color.FromArgb(170, 0, 0) : Color.FromArgb(0, 110, 0);
        _state.Text = s;
    }

    void ApplyTexts()
    {
        Text = T("title");
        _head.Text = T("head");
        _gNow.Text = T("grpNow");
        _bOff.Text = T("btnOff");
        _bOn.Text = T("btnOn");
        _bBlink.Text = T("btnBlink");
        _gAuto.Text = T("grpAuto");
        _chkAuto.Text = T("chkBoot");
        _chkWake.Text = T("chkWake");
        RenderStatus();
    }

    MainForm()
    {
        LoadLang();

        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(400, 252);
        Font = new Font("Segoe UI", 9f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        _head = new Label
        {
            Location = new Point(14, 13),
            AutoSize = true,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };

        _lang = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(291, 10),
            Size = new Size(95, 22)
        };
        _lang.Items.AddRange(new object[] { "English", "Русский" });
        _lang.SelectedIndex = _ru ? 1 : 0;
        _lang.SelectedIndexChanged += (s, e) =>
        {
            bool ru = _lang.SelectedIndex == 1;
            if (ru == _ru) return;
            _ru = ru; SaveLang(); ApplyTexts();
        };

        _gNow = new GroupBox { Location = new Point(14, 44), Size = new Size(372, 62) };
        _bOff = new Button { Location = new Point(12, 22), Size = new Size(110, 28) };
        _bOn = new Button { Location = new Point(130, 22), Size = new Size(110, 28) };
        _bBlink = new Button { Location = new Point(248, 22), Size = new Size(110, 28) };
        _bOff.Click += (s, e) => SetLed(0x00, "stOff");
        _bOn.Click += (s, e) => SetLed(0x80, "stOn");
        _bBlink.Click += (s, e) => SetLed(0xC0, "stBlink");
        _gNow.Controls.AddRange(new Control[] { _bOff, _bOn, _bBlink });

        _gAuto = new GroupBox { Location = new Point(14, 118), Size = new Size(372, 84) };
        _chkAuto = new CheckBox { Location = new Point(12, 24), AutoSize = true };
        _chkWake = new CheckBox { Location = new Point(12, 50), AutoSize = true };
        _chkAuto.CheckedChanged += (s, e) => { if (!_loading) ApplyTask(); };
        _chkWake.CheckedChanged += (s, e) => { if (!_loading) ApplyTask(); };
        _gAuto.Controls.AddRange(new Control[] { _chkAuto, _chkWake });

        _state = new Label { Location = new Point(14, 210), Size = new Size(372, 34) };

        Controls.AddRange(new Control[] { _head, _lang, _gNow, _gAuto, _state });
        ApplyTexts();

        Load += (s, e) =>
        {
            bool missing = !File.Exists(ExePath) || !File.Exists(Path.Combine(_dir, "WinRing0x64.dll"));
            bool a, w; ReadTaskState(out a, out w);
            _chkAuto.Checked = a; _chkWake.Checked = w;
            _loading = false;
            SetStatus(missing ? "noFiles" : "ready");
        };
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
