using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace YourNamespace
{

    public sealed class LibraryEntryPoint
    {
        private static string DLLDirectory = "";
        private static List<string> DLLDirectoryExpected = new List<string>();
        private static bool isInitialized = false;
        private static readonly object initializationLock = new object();

        public static string libraryDir { get; private set; } = "";

        // This static constructor will be called  when the DLL is loaded
        static LibraryEntryPoint()
        {
            // Use a lock to ensure thread safety
            lock (initializationLock)
            {
                if (!isInitialized)
                {

#if DEBUG
                    // Force exceptions to be in English
                    System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
#endif


                    Assembly thisAssem = typeof(LibraryEntryPoint).Assembly;
#if DEBUG

                    Console.WriteLine($"Loaded {thisAssem.GetName().Name}");
#endif

                    // Setup DLL dependencies
                    libraryDir = Path.GetDirectoryName(thisAssem.Location);

                    string libDepFolder = Path.Combine(libraryDir, thisAssem.GetCustomAttribute<AssemblyTitleAttribute>().Title);

                    SetupDllDependencies(libDepFolder);

                }
            }

            isInitialized = true;
        }

        static public void SetupDllDependencies(string dependencyDirPath)
        {
            DLLDirectory = dependencyDirPath;

            if (Directory.Exists(DLLDirectory))
            {
                DLLDirectoryExpected = Directory.GetFiles(DLLDirectory, "*.dll").Select(f => Path.GetFileName(f)).ToList();
            }

            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += ResolveAssembly;
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
        }

        static private Assembly ResolveAssembly(Object sender, ResolveEventArgs e)
        {
            Assembly res = null;
            string dllName = $"{e.Name.Split(',')[0]}.dll";
            if (DLLDirectoryExpected.Count > 0 && !DLLDirectoryExpected.Contains(dllName))
            {
                return res;
            }

            string path = Path.Combine(DLLDirectory, dllName);
            try
            {
                res = System.Reflection.Assembly.LoadFile(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to load {path}");
                Console.WriteLine(ex.ToString());
            }
            return res;
        }
    }

}

namespace MusicBeePlugin
{
    using plugin;
    using plugin.Properties;
    using System.Configuration;
    using System.Diagnostics;
    using System.Drawing;
    using System.Threading;
    using System.Windows.Forms;
    using YourNamespace;

    public partial class Plugin
    {
        // Required so entrypoint can be called
        static private LibraryEntryPoint entryPoint = new LibraryEntryPoint();

        // MusicBee API initialisation
        public static MusicBeeApiInterface mbApiInterface;
        private PluginInfo about = new PluginInfo();
        public string stringVer = "";

        // MusicBrainz API instance
        public MusicBrainzWebService mbz = new MusicBrainzWebService();

        // cancellation token
        CancellationTokenSource currentCancelSource;

        // expose shared controls as public variables, so it can be easily accessed by other functions.
        public TextBox mbzUserInputBox;
        public Label userAuthenticatedLabel;
        LinkLabel mbzAuthLabel;
        LinkLabel mbzCancelLabel;
        public TableLayoutPanel authConfigPanel;
        public TableLayoutPanel postAuthConfigPanel;

        // This is the list of tag bindings that are used in the plugin.

        public static Dictionary<string, MetaDataType> tagBindings = new Dictionary<string, MetaDataType>
        {
            {"genre",    MetaDataType.Genre },
            {"mood",     MetaDataType.Mood },
            {"occasion", MetaDataType.Occasion },
            {"keywords", MetaDataType.Keywords },
            {"custom1",  MetaDataType.Custom1 },
            {"custom2",  MetaDataType.Custom2 },
            {"custom3",  MetaDataType.Custom3},
            {"custom4",  MetaDataType.Custom4},
            {"custom5",  MetaDataType.Custom5},
            {"custom6",  MetaDataType.Custom6},
            {"custom7",  MetaDataType.Custom7},
            {"custom8",  MetaDataType.Custom8},
            {"custom9",  MetaDataType.Custom9},
            {"custom10", MetaDataType.Custom10},
            {"custom11", MetaDataType.Custom11},
            {"custom12", MetaDataType.Custom12},
            {"custom13", MetaDataType.Custom13},
            {"custom14", MetaDataType.Custom14},
            {"custom15", MetaDataType.Custom15},
            {"custom16", MetaDataType.Custom16}
        };

        // # MusicBee plugin initialisation functions
        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            Assembly thisAssem = typeof(Plugin).Assembly;

            // Change these attributes in the .csproj
            string name = thisAssem.GetCustomAttribute<AssemblyTitleAttribute>().Title;
            Version ver = thisAssem.GetName().Version;
            stringVer = $"{ver.Major}.{ver.Minor}.{ver.Revision}";
            string author = thisAssem.GetCustomAttribute<AssemblyCompanyAttribute>().Company;
            string description = thisAssem.GetCustomAttribute<AssemblyDescriptionAttribute>().Description;

            mbApiInterface = new MusicBeeApiInterface();
            mbApiInterface.Initialise(apiInterfacePtr);
            about.PluginInfoVersion = PluginInfoVersion;
            about.Name = name;
            about.Description = description;
            about.Author = author;
            about.TargetApplication = "";   //  the name of a Plugin Storage device or panel header for a dockable panel
            about.Type = PluginType.General;
            about.VersionMajor = (short)ver.Major;  // your plugin version
            about.VersionMinor = (short)ver.Minor;
            about.Revision = (short)ver.Revision;
            about.MinInterfaceVersion = MinInterfaceVersion;
            about.MinApiRevision = MinApiRevision;
            about.ReceiveNotifications = (ReceiveNotificationFlags.StartupOnly);
            about.ConfigurationPanelHeight = 90;   // height in pixels that musicbee should reserve in a panel for config settings. When set, a handle to an empty panel will be passed to the Configure function
            // DO NOT decrease this height without testing on 100% and 200% DPI scaling!
            
            AddMenuItems();

            return about;
        }

        public bool Configure(IntPtr panelHandle)
        {
            // save any persistent settings in a sub-folder of this path
            // string dataPath = mbApiInterface.Setting_GetPersistentStoragePath() + "\\mb_MusicBrainzSync";
            // saving in case there are plans to store settings outside of Properties.Settings in the future.

            // panelHandle will only be set if you set about.ConfigurationPanelHeight to a non-zero value
            // keep in mind the panel width is scaled according to the font the user has selected
            // if about.ConfigurationPanelHeight is set to 0, you can display your own popup window
            if (panelHandle != IntPtr.Zero)
            {

                Panel mainPanel = (Panel)Panel.FromHandle(panelHandle);
                mainPanel.AutoSize = true;

                // ## panel for authentication - table layouts are used to fix issues with positioning and hiDPI
                authConfigPanel = GenerateTableLayoutPanel(1, 2);

                TableLayoutPanel userInputPanel = GenerateTableLayoutPanel(2, 1);
                TableLayoutPanel authLinkPanel = GenerateTableLayoutPanel(1, 2);

                mbzAuthLabel = new LinkLabel();
                mbzAuthLabel.AutoSize = true;
                mbzAuthLabel.Text = "Log in to MusicBrainz";
                mbzAuthLabel.LinkColor = Color.FromArgb(mbApiInterface.Setting_GetSkinElementColour(
                    SkinElement.SkinInputControl, ElementState.ElementStateDefault, ElementComponent.ComponentForeground));

                mbzCancelLabel = new LinkLabel();
                mbzCancelLabel.AutoSize = true;
                mbzCancelLabel.Text = "Cancel login (auto after 1 min)";
                mbzCancelLabel.LinkColor = Color.FromArgb(mbApiInterface.Setting_GetSkinElementColour(
                    SkinElement.SkinInputControl, ElementState.ElementStateDefault, ElementComponent.ComponentForeground));
                mbzCancelLabel.Visible = false;

                authLinkPanel.Controls.Add(mbzAuthLabel, 0, 0);
                authLinkPanel.Controls.Add(mbzCancelLabel, 0, 1);

                authConfigPanel.Controls.Add(userInputPanel, 0, 0);
                authConfigPanel.Controls.Add(authLinkPanel, 0, 1);
                mainPanel.Controls.Add(authConfigPanel);

                // ### authentication panel events
                mbzAuthLabel.LinkClicked += new LinkLabelLinkClickedEventHandler(mbzAuthLabel_LinkClicked);
                mbzCancelLabel.LinkClicked += new LinkLabelLinkClickedEventHandler(mbzCancelLabel_LinkClicked);
                // ## post-auth / logged in panel
                postAuthConfigPanel = GenerateTableLayoutPanel(1, 3); postAuthConfigPanel.Hide();

                userAuthenticatedLabel = new Label();
                userAuthenticatedLabel.AutoSize = true;
                userAuthenticatedLabel.Padding = new Padding(0, 0, 0, 5);

                LinkLabel configLinkLabel = new LinkLabel();
                configLinkLabel.AutoSize = true;
                configLinkLabel.Text = "Configure tag bindings";
                configLinkLabel.LinkColor = Color.FromArgb(mbApiInterface.Setting_GetSkinElementColour(
                    SkinElement.SkinInputControl, ElementState.ElementStateDefault, ElementComponent.ComponentForeground));
                configLinkLabel.Padding = new Padding(0, 0, 0, 5);

                LinkLabel revokeAccessLabel = new LinkLabel();
                revokeAccessLabel.AutoSize = true;
                revokeAccessLabel.Text = "Log out from MusicBrainz";
                revokeAccessLabel.LinkColor = Color.FromArgb(mbApiInterface.Setting_GetSkinElementColour(
                    SkinElement.SkinInputControl, ElementState.ElementStateDefault, ElementComponent.ComponentForeground));
                postAuthConfigPanel.Controls.Add(userAuthenticatedLabel, 0, 0);
                postAuthConfigPanel.Controls.Add(configLinkLabel, 0, 1);
                postAuthConfigPanel.Controls.Add(revokeAccessLabel, 0, 2);
                mainPanel.Controls.Add(postAuthConfigPanel);

                // ## post-auth panel events
                configLinkLabel.LinkClicked += new LinkLabelLinkClickedEventHandler(tagBindingConfigLabel_LinkClicked);
                revokeAccessLabel.LinkClicked += new LinkLabelLinkClickedEventHandler(revokeAccessLabel_Clicked);

                // Hide the authentication panel if the user is already authenticated to MusicBrainz, or vice versa if not logged in.
                if (!string.IsNullOrEmpty(Settings.Default.refreshToken))
                {
                    userAuthenticatedLabel.Text = $"Logged in as {Settings.Default.cachedUsername}";
                    mbz_OnLoginSuccessful(this, Settings.Default.cachedUsername);
                    authConfigPanel.Hide(); postAuthConfigPanel.Show();
                }
                else
                {
                    postAuthConfigPanel.Hide(); authConfigPanel.Show();
                }
            }

            return false;
        }

        // receive event notifications from MusicBee
        // you need to set about.ReceiveNotificationFlags = PlayerEvents to receive all notifications, and not just the startup event
        public async Task ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            // perform some action depending on the notification type
            switch (type)
            {
                case NotificationType.PluginStartup:
                    // perform startup initialisation
                    Debug.WriteLine($"[mbz_MusicBrainzSync] Plugin initialised - version: {stringVer} ");
                    mbz.OAuthLoginCancelled += mbz_OnOAuthCancelled;
                    mbz.LoginSuccessful += mbz_OnLoginSuccessful;
                    mbz.AccessRevoked += mbz_OnAccessRevoked;
                    mbz.ErrorOccurred += mbz_OnErrorOccurred;
                    bool MeBMigrationNeeded =
                        (!plugin.Properties.Settings.Default.MetaBrainzMigrationDone
                        && !string.IsNullOrEmpty(Settings.Default.refreshToken));

                    if (MeBMigrationNeeded)
                    {
                        // all that's needed is to clear the refresh token.
                        plugin.Properties.Settings.Default.refreshToken = string.Empty;
                        MessageBox.Show("You have been logged out from mb_MusicBrainz due to a migration to MetaBrainz. Please log in again to continue using the plugin.", "MusicBrainz Sync", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        Debug.WriteLine("[mb_MusicBrainzSync] Initialisation: No migration needed as user is logged out or user has logged in using MeB already.");
                    }

                    if (!string.IsNullOrEmpty(plugin.Properties.Settings.Default.refreshToken))
                    {
                        await mbz.RefreshUserAuthAsync();
                        mbApiInterface.MB_SetBackgroundTaskMessage($"mb_MusicBrainzSync: Logged in as {mbz.user}");
                    }

                    break;
            }
        }

        private void mbz_OnErrorOccurred(object sender, string error)
        {
            string errorMsg = @"An error occured when attempting to communicate to MusicBrainz:
                                
                                {0}";
            errorMsg = string.Format(errorMsg, error);
            MessageBox.Show(errorMsg, "mb_MusicBrainzSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // # configure panel UI functions
        private TableLayoutPanel GenerateTableLayoutPanel(int columns, int rows)
        {
            TableLayoutPanel tableLayoutPanel = new TableLayoutPanel();
            tableLayoutPanel.ColumnCount = columns;
            tableLayoutPanel.RowCount = rows;
            tableLayoutPanel.Dock = DockStyle.Fill;
            tableLayoutPanel.AutoSize = true;

            for (int i = 0; i < columns; i++)
            {
                tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }

            for (int i = 0; i < rows; i++)
            {
                tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            return tableLayoutPanel;
        }

        private void mbz_OnLoginSuccessful(object sender, string username)
        {
            Debug.WriteLine("[Plugin] Login successful event received.");
            if (userAuthenticatedLabel != null)
                userAuthenticatedLabel.Text = $"Logged in as {username}";
            if (authConfigPanel != null && postAuthConfigPanel != null)
            {
                authConfigPanel.Hide(); postAuthConfigPanel.Show();
            }
        }

        // # Plugin config panel events
        private void mbzAuthLabel_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
        {
            currentCancelSource = new CancellationTokenSource();
            currentCancelSource.CancelAfter(60000);

            string mbzAuthUrl = mbz.GetAuthenticationURL();
            mbz.StartOAuth(currentCancelSource.Token);
            OpenURL(mbzAuthUrl);
            mbzAuthLabel.Enabled = false;
            mbzCancelLabel.Show();
        }

        private void mbz_OnOAuthCancelled(object sender, EventArgs e)
        {
            mbzCancelLabel.Hide();
            mbzAuthLabel.Enabled = true;
        }

        private void mbz_OnAccessRevoked(object sender, EventArgs e)
        {
            authConfigPanel.Show(); postAuthConfigPanel.Hide();
        }


        private void mbzCancelLabel_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
        {
            currentCancelSource.Cancel();
        }

        private void tagBindingConfigLabel_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
        {
            // open the tag binding config window
            TagBindingConfig tagBindingConfig = new TagBindingConfig();
            tagBindingConfig.ShowDialog();
        }

        private async void revokeAccessLabel_Clicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
        {
            await mbz.RevokeAccess();
        }

        /// <summary>
        /// Adds the menu items and hotkeys to the currently running MusicBee interface.
        /// </summary>
        private void AddMenuItems()
        {

            // # context menu items
            // context.Main is the right-click menu for tracks and albums

            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz", "", null);
            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz/Sync Tags and Ratings", "", SendAllData);
            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz/Retrieve Tags and Ratings", "", GetAllData);
            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz/Open Release Group in Browser", "", OpenReleaseGroupURL);
            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz/Open Release in Browser", "", OpenReleaseURL);
            mbApiInterface.MB_AddMenuItem($"context.Main/MusicBrainz/Open Recording in Browser", "", OpenRecordingURL);

            // ## debug sub-menu items
#if DEBUG
            mbApiInterface.MB_AddMenuItem($"context.Main/MB SYNC DEBUG", "", null);
            mbApiInterface.MB_AddMenuItem($"context.Main/MB SYNC DEBUG/Open JSON in Browser: Recording", "", OpenJSONRecording);
            mbApiInterface.MB_AddMenuItem($"context.Main/MB SYNC DEBUG/Open JSON in Browser: Release", "", OpenJSONRelease);
            mbApiInterface.MB_AddMenuItem($"context.Main/MB SYNC DEBUG/Open JSON in Browser: Release Group", "", OpenJSONReleaseGroup);
#endif

            // # hotkey entries
            mbApiInterface.MB_RegisterCommand("MusicBrainz: Sync Tags and Ratings", SendAllData);
            mbApiInterface.MB_RegisterCommand("MusicBrainz: Retrieve Tags and Ratings", GetAllData);
            mbApiInterface.MB_RegisterCommand("MusicBrainz: Open Release in Browser", OpenReleaseURL);
            mbApiInterface.MB_RegisterCommand("MusicBrainz: Open Release Group in Browser", OpenReleaseGroupURL);
            mbApiInterface.MB_RegisterCommand("MusicBrainz: Open Recording in Browser", OpenRecordingURL);

            Debug.WriteLine("[Plugin.AddMenuItems] Done");
        }

        async private void SendAllData(object sender, EventArgs args)
        {
            if (CheckWarning("set"))
            {
                await SendData();
            } 
        }

        async private void GetAllData(object sender, EventArgs args)
        {
            if (CheckWarning("get"))
            {
                await GetAndSaveData();
            }
        }

        private bool CheckWarning(string actionType)
        {
            // TODO allow the user to be notified again and clarify WHAT is being sent to MusicBrainz - set this to Yes/No/Cancel.
            SettingsProperty currentSetting = (actionType == "set") ? Settings.Default.Properties["setWarningAcknowledged"] : Settings.Default.Properties["getWarningAcknowledged"];
            bool currentSettingValue = (bool)Settings.Default.PropertyValues[currentSetting.Name].PropertyValue;
            if (currentSettingValue == true)
            {
                return true;
            }
            else
            {
                string warningText = (actionType == "set") ?
                    "Warning: You are about to send data to MusicBrainz. This action could result in data on MusicBrainz being overwritten." : 
                    "Warning: You are about to overwrite data on your files with data from MusicBrainz.";
                DialogResult warning = MessageBox.Show(warningText + "\n\n" +
                    "Unless you have backups, this action is irreversible. Do you wish to proceed? This dialog will only appear once.", "MusicBrainz Sync", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (warning == DialogResult.Yes)
                {
                    Settings.Default.PropertyValues[currentSetting.Name].PropertyValue = true;
                    Settings.Default.Save();
                    return true;
                }
                else
                {
                    mbApiInterface.MB_SetBackgroundTaskMessage("Task aborted due to user.");
                    return false;
                }
            }
        }

        private void OpenRecordingURL(object sender, EventArgs args)
        {
            _ = OpenRecordingURLAsync(sender, args);
        }

        private void OpenReleaseURL(object sender, EventArgs args)
        {
            _ = OpenReleaseURLAsync(sender, args);
        }

        private void OpenReleaseGroupURL(object sender, EventArgs args)
        {
            _ = OpenReleaseGroupURLAsync(sender, args);
        }

        private async Task OpenRecordingURLAsync(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            try
            {
                OpenURL(GenerateMusicBrainzURL(track, "recording"));
            }
            catch (ArgumentException)
            {
                DisplayURLError();
            }
            
        }

        private async Task OpenReleaseURLAsync(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            try
            {
                OpenURL(GenerateMusicBrainzURL(track, "release"));
            }
            catch (ArgumentException)
            {
                DisplayURLError();
            }
        }

        private async Task OpenReleaseGroupURLAsync(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            try
            {
                OpenURL(GenerateMusicBrainzURL(track, "release-group"));
            }
            catch (ArgumentException)
            {
                DisplayURLError();
            }
        }

        private string GenerateMusicBrainzURL(MusicBeeTrack track, string entityType)
        {
            string MBID = string.Empty;
            string MusicBrainzServer = mbz.MusicBrainzServerUri;
            switch (entityType)
            {
                case "release-group":
                    MBID = track.MusicBrainzReleaseGroupId;
                    break;
                case "release":
                    MBID = track.MusicBrainzReleaseId;
                    break;
                case "recording":
                    MBID = track.MusicBrainzRecordingId;
                    break;
            }
            if (!string.IsNullOrEmpty(MBID))
            {
                string URL = "https://" + MusicBrainzServer + "/" + entityType + "/" + MBID;
                return URL;
            }
            else
            {
                throw new ArgumentException();
            }
        }

        private void OpenURL(string url)
        {
            try
            {
                Process.Start(url);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // if there is no default web browser or the URL is invalid.
                Clipboard.SetText(url);
                MessageBox.Show("Could not open the default web browser. The URL has been copied to your clipboard.\n\n" +
                    "Please copy and paste the URL into your browser.", "MusicBrainz Sync", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                // any other errors we haven't caught.
                Debug.WriteLine($"[Plugin.mbzAuthLabel_LinkClicked] Failed to open URL due to exception: {ex.Message}");
                Clipboard.SetText(url);
                MessageBox.Show("An unexpected error occurred. The authentication URL has been copied to your clipboard.\n\n" +
                    "Please copy and paste the URL into your browser.\n\n" +
                    $"Exception message: {ex.Message}", "MusicBrainz Sync", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DisplayURLError()
        {
            // simple, but allows for easier editing this way.
            MessageBox.Show("There was no MusicBrainz ID for the track and entity type you were trying to open.\n\n" +
                    "Make sure to check if the tag for such ID exists, using MusicBee's Tag Inspector or a supported tag editor like MusicBrainz Picard.", "MusicBrainz Sync", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // I'm not going to spam-open windows... :|
        private async Task<MusicBeeTrack> GetFirstTrackInSelection()
        {
            mbApiInterface.Library_QueryFilesEx("domain=SelectedFiles", out string[] files);
            List<MusicBeeTrack> tracks = await Task.Run(() => files.Select(file => new MusicBeeTrack(file)).ToList());
            MusicBeeTrack track = tracks[0];
            return track;
        }

#if DEBUG
        private void OpenJSONDataInBrowser(MusicBeeTrack track, string entityType)
        {
            string MBID = string.Empty;
            string MusicBrainzServer = mbz.MusicBrainzServerUri;
            switch (entityType)
            {
                case "release-group":
                    MBID = track.MusicBrainzReleaseGroupId;
                    break;
                case "release":
                    MBID = track.MusicBrainzReleaseId;
                    break;
                case "recording":
                    MBID = track.MusicBrainzRecordingId;
                    break;
            }
            string URL = MusicBrainzServer + "/ws/2/" + entityType + "/" + MBID + "?fmt=json&inc=tags+genres+user-tags+user-genres";
            if (entityType == "release") URL += "+recordings"; 
            Process.Start("https://" + URL);
        }

        private async void OpenJSONRecording(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            OpenJSONDataInBrowser(track, "recording");
        }

        private async void OpenJSONRelease(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            OpenJSONDataInBrowser(track, "release");
        }

        private async void OpenJSONReleaseGroup(object sender, EventArgs args)
        {
            MusicBeeTrack track = await GetFirstTrackInSelection();
            OpenJSONDataInBrowser(track, "release-group");
        }
#endif
    }
}

