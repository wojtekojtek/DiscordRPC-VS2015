//------------------------------------------------------------------------------
// <copyright file="DiscordRichPresencePackage.cs" company="wojtekojtek">
//     Copyright (c) wojtekojtek.  All rights reserved.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Timers;
using System.Windows.Forms;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Win32;
using EnvDTE;
using EnvDTE80;
using Newtonsoft.Json.Linq;
using DiscordRPC;

namespace DiscordRichPresence
{
    /// <summary>
    /// This is the class that implements the package exposed by this assembly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The minimum requirement for a class to be considered a valid package for Visual Studio
    /// is to implement the IVsPackage interface and register itself with the shell.
    /// This package uses the helper classes defined inside the Managed Package Framework (MPF)
    /// to do it: it derives from the Package class that provides the implementation of the
    /// IVsPackage interface and uses the registration attributes defined in the framework to
    /// register itself and its components with the shell. These attributes tell the pkgdef creation
    /// utility what data to put into .pkgdef file.
    /// </para>
    /// <para>
    /// To get loaded into VS, the package must be referred by &lt;Asset Type="Microsoft.VisualStudio.VsPackage" ...&gt; in .vsixmanifest file.
    /// </para>
    /// </remarks>
    [PackageRegistration(UseManagedResourcesOnly = true)]
    [InstalledProductRegistration("#110", "#112", "1.0", IconResourceID = 400)]
    [ProvideAutoLoad(UIContextGuids80.NoSolution)]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideOptionPage(typeof(DiscordRichPresenceOptions), "Discord Rich Presence", "General", 0, 0, true)]
    [Guid(DiscordRichPresencePackage.PackageGuidString)]
    [SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1650:ElementDocumentationMustBeSpelledCorrectly", Justification = "pkgdef, VS and vsixmanifest are valid VS terms")]
    public sealed class DiscordRichPresencePackage : Package
    {
        /// <summary>
        /// DiscordRichPresencePackage GUID string.
        /// </summary>
        public const string PackageGuidString = "f613ec45-3855-44f8-b056-63c16b17ea17";

        private System.Timers.Timer updateTimer;
        private long _startTimestamp;
        private NamedPipeClientStream _pipe;
        private string _lastJson;

        private DiscordRichPresenceOptions Options => (DiscordRichPresenceOptions)GetDialogPage(typeof(DiscordRichPresenceOptions));

        /// <summary>
        /// Initializes a new instance of the <see cref="DiscordRichPresence"/> class.
        /// </summary>
        public DiscordRichPresencePackage()
        {
            // Inside this method you can place any initialization code that does not require
            // any Visual Studio service because at this point the package object is created but
            // not sited yet inside Visual Studio environment. The place to do all the other
            // initialization is the Initialize method.
        }

        #region Package Members

        /// <summary>
        /// Initialization of the package; this method is called right after the package is sited, so this is the place
        /// where you can put all the initialization code that rely on services provided by VisualStudio.
        /// </summary>
        protected override void Initialize()
        {
            try 
            {
                _startTimestamp = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;

                updateTimer = new System.Timers.Timer(2000);
                updateTimer.Elapsed += UpdateDiscordPresence;
                updateTimer.Start();
                
                var dte2 = (EnvDTE80.DTE2)GetGlobalService(typeof(EnvDTE.DTE));
                if (dte2 != null)
                {
                    var solutionEvents = dte2.Events.SolutionEvents;
                    solutionEvents.ProjectAdded += new _dispSolutionEvents_ProjectAddedEventHandler(OnProjectOpened);
                    solutionEvents.AfterClosing += new _dispSolutionEvents_AfterClosingEventHandler(OnSolutionClosed);
                    var docEvents = dte2.Events.DocumentEvents;
                    docEvents.DocumentOpened += new _dispDocumentEvents_DocumentOpenedEventHandler(OnDocumentOpened);
                    var windowEvents = dte2.Events.WindowEvents;
                    windowEvents.WindowActivated += new _dispWindowEvents_WindowActivatedEventHandler(OnWindowActivated);
                }
                
            }
            catch { }
            base.Initialize();
        }


        private void UpdateDiscordPresence(Object source, System.Timers.ElapsedEventArgs e)
        {
            try 
            {
                var dte = (EnvDTE.DTE)GetGlobalService(typeof(EnvDTE.DTE));
                if (dte != null)
                {
                    int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                    string json;
                    bool hasSolution = dte.Solution != null && !string.IsNullOrEmpty(dte.Solution.FullName);
                    string solutionName = hasSolution ? Path.GetFileNameWithoutExtension(dte.Solution.FullName) : "";

                    if (dte.ActiveDocument != null && hasSolution)
                    {
                        var opts = Options;
                        TextSelection selection = (TextSelection)dte.ActiveDocument.Selection;
                        string lineCol = opts.ShowLineCol ? " " + selection.CurrentLine + ":" + selection.CurrentColumn : "";
                        string details = (opts.ShowFileName ? dte.ActiveDocument.Name : "Visual Studio 2015") + lineCol;
                        string state = opts.ShowSolutionName ? solutionName : "";
                        string largeText = opts.ShowSolutionName ? solutionName : "Visual Studio 2015";
                        json = "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + pid + ",\"activity\":{\"details\":\"" + details + "\",\"state\":\"" + state + "\",\"timestamps\":{\"start\":" + _startTimestamp + "},\"assets\":{\"large_image\":\"vs2015\",\"large_text\":\"" + largeText + "\"}}},\"nonce\":\"1\"}";
                    }
                    else
                    {
                        json = "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + pid + ",\"activity\":{\"details\":\"Idling\",\"timestamps\":{\"start\":" + _startTimestamp + "},\"assets\":{\"large_image\":\"vs2015\",\"large_text\":\"Visual Studio 2015\"}}},\"nonce\":\"1\"}";
                    }

                    if (json == _lastJson) return;
                    _lastJson = json;
                    try
                    {
                        if (_pipe == null || !_pipe.IsConnected)
                        {
                            _pipe?.Dispose();
                            _pipe = new NamedPipeClientStream(".", "discord-ipc-0", PipeDirection.InOut);
                            _pipe.Connect(1000);
                            SendIpcMessage(_pipe, 0, "{\"v\":1,\"client_id\":\"" + Options.ClientId + "\"}");
                            byte[] handshakeBuf = new byte[4096];
                            _pipe.Read(handshakeBuf, 0, handshakeBuf.Length);
                        }

                        SendIpcMessage(_pipe, 1, json);
                        byte[] responseBuf = new byte[4096];
                        if (_pipe.CanRead) _pipe.Read(responseBuf, 0, responseBuf.Length);
                    }
                    catch (Exception)
                    {
                        _pipe?.Dispose();
                        _pipe = null;
                    }
                }
            }
            catch { }
        }

        private void SendIpcMessage(NamedPipeClientStream pipe, int opcode, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json);
            byte[] header = new byte[8];
            BitConverter.GetBytes(opcode).CopyTo(header, 0);
            BitConverter.GetBytes(payload.Length).CopyTo(header, 4);
            pipe.Write(header, 0, 8);
            pipe.Write(payload, 0, payload.Length);
            pipe.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                updateTimer?.Stop();
                try
                {
                    if (_pipe != null && _pipe.IsConnected)
                    {
                        int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                        SendIpcMessage(_pipe, 1, "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + pid + ",\"activity\":null},\"nonce\":\"2\"}");
                        _pipe.Dispose();
                    }
                }
                catch { }
            }
            base.Dispose(disposing);
        }

        private void OnProjectOpened(Project project) => UpdateDiscordPresence(null, null);
        private void OnSolutionClosed() => UpdateDiscordPresence(null, null);
        private void OnDocumentOpened(Document document) => UpdateDiscordPresence(null, null);
        private void OnWindowActivated(Window gotFocus, Window lostFocus) => UpdateDiscordPresence(null, null);

        #endregion
    }
}
