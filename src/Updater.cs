using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace TrayDisplays
{
    internal sealed class UpdateInfo
    {
        public Version Version;
        public string PackageName;
        public string PackageUrl;
        public string ChecksumsUrl;
    }

    // Update from the GitHub releases produced by .github/workflows/release.yml:
    // a zip containing TrayDisplays.exe, along with SHA256SUMS.
    internal static class Updater
    {
        public const string ReleasesPage = "https://github.com/sebsebseb1982/tray-displays/releases/latest";

        private const string LatestApi = "https://api.github.com/repos/sebsebseb1982/tray-displays/releases/latest";
        private const string ExeName = "TrayDisplays.exe";
        private const string ChecksumsName = "SHA256SUMS";

        // Version written by build.ps1; 0.0.0 for a local build.
        public static Version CurrentVersion
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        // Version as shown in the panel and the menu.
        public static string VersionLabel
        {
            get
            {
                Version v = CurrentVersion;
                return v == new Version(0, 0, 0) ? L.T("version.local") : "v" + v;
            }
        }

        // Returns the latest release if it is newer than `current`, otherwise null.
        public static UpdateInfo Check(Version current)
        {
            string json;
            using (WebClient web = CreateClient())
            {
                json = web.DownloadString(LatestApi);
            }

            Dictionary<string, object> release =
                (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);

            Version latest;
            if (!Version.TryParse(((string)release["tag_name"]).TrimStart('v'), out latest) || latest <= current)
            {
                return null;
            }

            UpdateInfo info = new UpdateInfo();
            info.Version = latest;
            foreach (object item in (object[])release["assets"])
            {
                Dictionary<string, object> asset = (Dictionary<string, object>)item;
                string name = (string)asset["name"];
                string url = (string)asset["browser_download_url"];
                if (name == ChecksumsName)
                {
                    info.ChecksumsUrl = url;
                }
                else if (name.EndsWith("-windows-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    info.PackageName = name;
                    info.PackageUrl = url;
                }
            }
            // Incomplete release (assets not uploaded yet): try again at the next start.
            return info.PackageUrl == null || info.ChecksumsUrl == null ? null : info;
        }

        // Downloads, verifies and replaces `exePath`. A running exe cannot be overwritten,
        // but it can be renamed: it becomes .old, deleted at the next start.
        public static void Install(UpdateInfo info, string exePath)
        {
            byte[] package;
            string checksums;
            using (WebClient web = CreateClient())
            {
                checksums = web.DownloadString(info.ChecksumsUrl);
                package = web.DownloadData(info.PackageUrl);
            }

            Verify(package, checksums, info.PackageName);

            string fresh = exePath + ".new";
            string old = exePath + ".old";
            Extract(package, fresh);

            if (File.Exists(old))
            {
                File.Delete(old);
            }
            File.Move(exePath, old);
            try
            {
                File.Move(fresh, exePath);
            }
            catch
            {
                File.Move(old, exePath);
                throw;
            }
        }

        // Deletes the old exe left by Install; the previous process may take a moment
        // to exit.
        public static void Cleanup(string exePath)
        {
            string old = exePath + ".old";
            for (int attempt = 0; attempt < 5 && File.Exists(old); attempt++)
            {
                try
                {
                    File.Delete(old);
                }
                catch (IOException)
                {
                    Thread.Sleep(500);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(500);
                }
            }
        }

        private static WebClient CreateClient()
        {
            // TLS 1.2, required by GitHub and not always enabled by default on .NET Framework 4.x.
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;

            WebClient web = new WebClient();
            web.Encoding = Encoding.UTF8;
            web.Headers[HttpRequestHeader.UserAgent] = "TrayDisplays"; // required by the GitHub API
            return web;
        }

        // sha256sum format: "<checksum>  <file>".
        private static void Verify(byte[] package, string checksums, string packageName)
        {
            string actual;
            using (SHA256 sha = SHA256.Create())
            {
                actual = BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "");
            }

            foreach (string line in checksums.Split('\n'))
            {
                string[] parts = line.Split(new char[] { ' ', '*', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[1] == packageName)
                {
                    if (string.Equals(parts[0], actual, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    throw new InvalidDataException(L.T("update.badChecksum", packageName));
                }
            }
            throw new InvalidDataException(L.T("update.noChecksum", packageName));
        }

        private static void Extract(byte[] package, string destination)
        {
            using (ZipArchive zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = zip.GetEntry(ExeName);
                if (entry == null)
                {
                    throw new InvalidDataException(L.T("update.missingExe", ExeName));
                }
                entry.ExtractToFile(destination, true);
            }
        }
    }
}
