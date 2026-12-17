using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GitUpdater.Launcher
{
    /// <summary>
    /// Versión ligera de GitUpdater: este exe pesa poco porque no lleva .NET dentro.
    ///  1. Comprueba si el equipo tiene .NET 10 (Desktop Runtime). Si no, pide permiso, lo descarga de Microsoft,
    ///     verifica su firma digital y lo instala.
    ///  2. Saca GitUpdater a %LocalAppData%\GitUpdater\app y lo arranca.
    /// Modos de prueba (no descargan ni instalan nada):  --status   y   --verify &lt;archivo&gt;
    /// </summary>
    internal static class Program
    {
        // Enlace oficial de Microsoft: siempre apunta al último instalador del Desktop Runtime 10 para x64.
        internal const string RuntimeUrl = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";
        private const int RequiredMajor = 10;
        private const string Title = "GitUpdater";

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 y 1.3

                if (args.Length >= 1 && (args[0] == "--status" || args[0] == "--verify"))
                {
                    AttachConsole(-1); // al ser una aplicación de ventanas, así puede escribir en la consola desde la que se lanzó
                    return args[0] == "--status" ? Status() : args.Length >= 2 ? Verify(args[1]) : 1;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                return Launch(args);
            }
            catch (Exception ex)
            {
                MessageBox.Show("No se pudo iniciar GitUpdater:\n\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        // ── Modos de prueba ──────────────────────────────────────────────────────────

        private static int Status()
        {
            var found = FindRuntime();
            Console.Out.WriteLine("runtime: " + (found ?? "no encontrado"));
            Console.Out.WriteLine("payload: " + (HasPayload() ? PayloadHash() : "no incluido"));
            Console.Out.WriteLine("destino: " + AppExe());
            Console.Out.WriteLine("descarga: " + RuntimeUrl);
            return found != null ? 0 : 2;
        }

        private static int Verify(string path)
        {
            string signer;
            var ok = Signature.IsValid(path, out signer);
            Console.Out.WriteLine((ok ? "valida: " : "invalida: ") + signer);
            return ok ? 0 : 1;
        }

        // ── Arranque normal ──────────────────────────────────────────────────────────

        private static int Launch(string[] args)
        {
            if (!HasPayload())
            {
                MessageBox.Show("Este lanzador no lleva GitUpdater dentro (se compiló sin la aplicación).", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            if (FindRuntime() == null && !InstallRuntime()) return 1;

            var exe = Extract();
            var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(a => Quote(a)).ToArray())) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
            Process.Start(psi);
            return 0;
        }

        private static string Quote(string a)
        {
            return a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        // ── .NET ─────────────────────────────────────────────────────────────────────

        /// <summary>Versión del Desktop Runtime 10 instalada, o null si no hay ninguna.</summary>
        internal static string FindRuntime()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App"))
            {
                if (key != null)
                {
                    var hit = key.GetValueNames().Where(v => IsRequiredVersion(v)).OrderByDescending(v => v, StringComparer.Ordinal).FirstOrDefault();
                    if (hit != null) return hit;
                }
            }

            // Por si el registro no lo refleja (instalación por zip): carpeta compartida estándar.
            var shared = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files", "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (Directory.Exists(shared))
            {
                var dir = Directory.GetDirectories(shared).Select(d => Path.GetFileName(d)).FirstOrDefault(v => IsRequiredVersion(v));
                if (dir != null) return dir;
            }
            return null;
        }

        private static bool IsRequiredVersion(string v)
        {
            int dot = v.IndexOf('.');
            int major;
            return dot > 0 && int.TryParse(v.Substring(0, dot), out major) && major == RequiredMajor;
        }

        private static bool InstallRuntime()
        {
            var ask = MessageBox.Show(
                "GitUpdater necesita .NET " + RequiredMajor + " (Desktop Runtime) y no está instalado en este equipo.\n\n" +
                "Puedo descargar el instalador oficial de Microsoft (unos 55 MB), comprobar su firma digital e instalarlo. " +
                "Windows te pedirá permiso de administrador.\n\n¿Quieres descargarlo e instalarlo ahora?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ask != DialogResult.Yes) return false;

            var dir = Path.Combine(Path.GetTempPath(), "GitUpdater-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            var installer = Path.Combine(dir, "windowsdesktop-runtime-win-x64.exe");
            try
            {
                if (!DownloadDialog.Run(RuntimeUrl, installer)) return false;

                string signer;
                if (!Signature.IsValid(installer, out signer) || signer.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    MessageBox.Show("El archivo descargado no tiene una firma digital válida de Microsoft, así que no se va a ejecutar.\n\n" +
                                    "Puedes instalar .NET " + RequiredMajor + " Desktop Runtime a mano desde https://dotnet.microsoft.com/download",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                var go = MessageBox.Show("Descarga completada y verificada.\n\nFirmado por: " + signer + "\n\n¿Instalar ahora? Windows te pedirá permiso de administrador.",
                    Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (go != DialogResult.Yes) return false;

                var psi = new ProcessStartInfo(installer, "/install /quiet /norestart") { UseShellExecute = true, Verb = "runas" };
                int code;
                try
                {
                    using (var p = Process.Start(psi))
                    {
                        p.WaitForExit();
                        code = p.ExitCode;
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show("La instalación se canceló (no se concedió el permiso de administrador).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }

                // 0 = correcto, 3010 = correcto pero pide reiniciar (no hace falta para arrancar la aplicación).
                if ((code != 0 && code != 3010) || FindRuntime() == null)
                {
                    MessageBox.Show("La instalación de .NET no se completó (código " + code + ").", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                return true;
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // ── Aplicación incluida ──────────────────────────────────────────────────────

        private static Stream PayloadStream() { return Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.exe"); }
        private static bool HasPayload() { using (var s = PayloadStream()) return s != null; }

        private static string PayloadHash()
        {
            using (var s = PayloadStream())
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        private static string AppDir() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitUpdater", "app"); }
        private static string AppExe() { return Path.Combine(AppDir(), "GitUpdater.exe"); }

        /// <summary>
        /// Deja GitUpdater.exe en una carpeta fija (para que el inicio con Windows siempre apunte al mismo sitio)
        /// y lo renueva solo cuando este lanzador lleva una versión distinta.
        /// </summary>
        private static string Extract()
        {
            var exe = AppExe();
            var stamp = exe + ".sha256";
            var hash = PayloadHash();

            if (File.Exists(exe) && File.Exists(stamp) && File.ReadAllText(stamp).Trim() == hash) return exe;

            Directory.CreateDirectory(AppDir());
            var tmp = exe + ".nuevo";
            using (var src = PayloadStream())
            using (var dst = File.Create(tmp))
                src.CopyTo(dst);

            try
            {
                if (File.Exists(exe)) File.Delete(exe);
                File.Move(tmp, exe);
                File.WriteAllText(stamp, hash);
            }
            catch (Exception ex)
            {
                // Hay una copia en marcha (bloqueada): se usa esa y se actualizará la próxima vez.
                if (!(ex is IOException || ex is UnauthorizedAccessException) || !File.Exists(exe)) throw;
                try { File.Delete(tmp); } catch { }
            }
            return exe;
        }
    }

    /// <summary>Comprueba la firma digital (Authenticode) de un archivo con WinVerifyTrust.</summary>
    internal static class Signature
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO { public uint cbStruct; public IntPtr pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice;
            public uint fdwRevocationChecks; public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction;
            public IntPtr hWVTStateData; public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        public static bool IsValid(string path, out string signer)
        {
            signer = "";
            if (!File.Exists(path)) return false;

            var pathPtr = Marshal.StringToHGlobalUni(path);
            var filePtr = IntPtr.Zero;
            var dataPtr = IntPtr.Zero;
            try
            {
                var file = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = pathPtr };
                filePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(file, filePtr, false);

                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,            // sin ventanas
                    fdwRevocationChecks = 0,
                    dwUnionChoice = 1,         // un archivo
                    pFile = filePtr,
                    dwStateAction = 0,
                    dwProvFlags = 0x10,        // sin consultar listas de revocación (no necesita red)
                };
                dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(data, dataPtr, false);

                if (WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, dataPtr) != 0) return false;
            }
            finally
            {
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
                Marshal.FreeHGlobal(pathPtr);
            }

            try
            {
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                    signer = cert.Subject; // contiene O=Microsoft Corporation, CN=…
            }
            catch { signer = "(firmante desconocido)"; }
            return true;
        }
    }

    /// <summary>Descarga con barra de progreso y botón de cancelar.</summary>
    internal sealed class DownloadDialog : Form
    {
        private readonly Label label = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 12, 12, 0), Text = "Descargando .NET…" };
        private readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee };
        private readonly Button cancel = new Button { Text = "Cancelar", AutoSize = true };
        private WebClient client;
        private bool finished;
        private Exception error;
        private bool canceled;

        public static bool Run(string url, string dest)
        {
            using (var dlg = new DownloadDialog())
            {
                dlg.Start(url, dest);
                dlg.ShowDialog();
                if (dlg.canceled) return false;
                if (dlg.error != null)
                {
                    MessageBox.Show("No se pudo descargar .NET:\n\n" + dlg.error.Message + "\n\nPuedes instalarlo a mano desde https://dotnet.microsoft.com/download",
                        "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                return true;
            }
        }

        private DownloadDialog()
        {
            Text = "GitUpdater";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = false;
            ClientSize = new Size(440, 130);
            var barHost = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 6, 12, 6) };
            barHost.Controls.Add(bar);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
            buttons.Controls.Add(cancel);
            Controls.Add(barHost);
            Controls.Add(label);
            Controls.Add(buttons);
            cancel.Click += delegate { canceled = true; cancel.Enabled = false; label.Text = "Cancelando…"; if (client != null) client.CancelAsync(); };
        }

        private void Start(string url, string dest)
        {
            client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "GitUpdater";
            client.DownloadProgressChanged += (s, e) =>
            {
                if (e.TotalBytesToReceive <= 0) return;
                bar.Style = ProgressBarStyle.Continuous;
                bar.Maximum = 1000;
                bar.Value = (int)Math.Min(1000, e.BytesReceived * 1000 / e.TotalBytesToReceive);
                label.Text = string.Format("Descargando .NET…  {0:0.0} de {1:0.0} MB", e.BytesReceived / 1048576.0, e.TotalBytesToReceive / 1048576.0);
            };
            client.DownloadFileCompleted += (s, e) =>
            {
                if (e.Error != null) error = e.Error;
                else if (e.Cancelled) canceled = true;
                finished = true;
                Close();
            };
            Shown += delegate { client.DownloadFileAsync(new Uri(url), dest); };
            FormClosing += (s, e) => { if (!finished) e.Cancel = true; };
        }
    }
}
