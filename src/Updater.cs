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

    // Mise à jour depuis les releases GitHub produites par .github/workflows/release.yml :
    // un zip contenant TrayDisplays.exe, accompagné de SHA256SUMS.
    internal static class Updater
    {
        public const string ReleasesPage = "https://github.com/sebsebseb1982/tray-displays/releases/latest";

        private const string LatestApi = "https://api.github.com/repos/sebsebseb1982/tray-displays/releases/latest";
        private const string ExeName = "TrayDisplays.exe";
        private const string ChecksumsName = "SHA256SUMS";

        // Version inscrite par build.ps1 ; 0.0.0 pour un build local.
        public static Version CurrentVersion
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        // Version telle qu'affichée dans le panneau et le menu.
        public static string VersionLabel
        {
            get
            {
                Version v = CurrentVersion;
                return v == new Version(0, 0, 0) ? "build local" : "v" + v;
            }
        }

        // Renvoie la dernière release si elle est plus récente que `current`, sinon null.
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
            // Release incomplète (assets pas encore envoyés) : on réessaiera au prochain démarrage.
            return info.PackageUrl == null || info.ChecksumsUrl == null ? null : info;
        }

        // Télécharge, vérifie et remplace `exePath`. L'exe en cours d'exécution ne peut pas être
        // écrasé, mais il peut être renommé : il devient .old, supprimé au démarrage suivant.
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

        // Efface l'ancien exe laissé par Install ; le processus précédent peut mettre un instant
        // à se terminer.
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
            // TLS 1.2, exigé par GitHub et pas toujours activé par défaut sur .NET Framework 4.x.
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;

            WebClient web = new WebClient();
            web.Encoding = Encoding.UTF8;
            web.Headers[HttpRequestHeader.UserAgent] = "TrayDisplays"; // obligatoire pour l'API GitHub
            return web;
        }

        // Format sha256sum : "<empreinte>  <fichier>".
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
                    throw new InvalidDataException("Empreinte SHA256 incorrecte pour " + packageName);
                }
            }
            throw new InvalidDataException("Aucune empreinte SHA256 pour " + packageName);
        }

        private static void Extract(byte[] package, string destination)
        {
            using (ZipArchive zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = zip.GetEntry(ExeName);
                if (entry == null)
                {
                    throw new InvalidDataException(ExeName + " absent de l'archive");
                }
                entry.ExtractToFile(destination, true);
            }
        }
    }
}
