using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LOMChatSetup
{
	public sealed class GameInfo
	{
		public string GameDir;
		public string ExePath;
		public string ExeName;
		public string Arch;     // x64 / x86 / arm64
		public string Runtime;  // Mono / IL2CPP
	}

	public sealed class ReleaseInfo
	{
		public string Tag;
		public string Version;
		public string AssetName;
		public string AssetUrl;
	}

	// UI 가 오류 종류를 언어별 문구로 바꿀 수 있게 키를 들고 다니는 예외.
	public sealed class SetupException : Exception
	{
		public string Key;
		public string Arg;
		public SetupException(string key, string arg = null) : base(key) { Key = key; Arg = arg; }
	}

	// LOMChat 자동 설치의 비UI 핵심 로직: 게임 찾기 → BepInEx 최신 빌드 선택·설치 → GitHub 최신 LOMChat DLL 설치.
	public static class SetupCore
	{
		public const string Repo = "5thsun1-ux/Legend-of-Mortal-chat";
		public const string SteamAppId = "1859910";
		// 테스트에서 로컬 서버로 바꿔 끼울 수 있게 static 필드로 둔다.
		public static string BepInExBase = "https://builds.bepinex.dev";
		public static string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
		public static string BepInExPageUrl = BepInExBase + "/projects/bepinex_be";

		// 페이지를 못 받았을 때 쓰는 마지막으로 확인한 최신 빌드.
		private const string FallbackBuild = "794/BepInEx-Unity.{0}-win-{1}-6.0.0-be.794%2B54792c7.zip";

		private static readonly string[] BepInExRootItems = new string[] { "BepInEx", "doorstop_config.ini", "winhttp.dll", ".doorstop_version", "changelog.txt" };

		static SetupCore()
		{
			try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)(3072 | 768); } // TLS 1.2 | TLS 1.1
			catch
			{
				try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
			}
			try { ServicePointManager.Expect100Continue = false; } catch { }
		}

		// ── 게임 폴더·환경 감지 ───────────────────────────────────────────

		public static GameInfo DetectGame(string dir)
		{
			if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
			{
				return null;
			}
			string full;
			try { full = Path.GetFullPath(dir).TrimEnd('\\'); } catch { return null; }
			string exe = null;
			foreach (string name in new string[] { "Mortal.exe", "LegendOfMortal.exe" })
			{
				string p = Path.Combine(full, name);
				if (File.Exists(p)) { exe = p; break; }
			}
			if (exe == null)
			{
				return null;
			}
			// Mortal.exe 옆에 Mortal_Data 가 있어야 게임 루트로 인정한다(상위 폴더를 골랐을 때를 거르기 위함).
			string dataDir = Path.Combine(full, Path.GetFileNameWithoutExtension(exe) + "_Data");
			if (!Directory.Exists(dataDir))
			{
				return null;
			}
			GameInfo gi = new GameInfo();
			gi.GameDir = full;
			gi.ExePath = exe;
			gi.ExeName = Path.GetFileName(exe);
			gi.Arch = DetectArch(exe);
			gi.Runtime = File.Exists(Path.Combine(full, "GameAssembly.dll")) ? "IL2CPP" : "Mono";
			return gi;
		}

		// 실행 파일 PE 헤더로 아키텍처 판별(x64/x86/arm64). 실패하면 x64.
		private static string DetectArch(string exePath)
		{
			try
			{
				using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
				using (BinaryReader br = new BinaryReader(fs))
				{
					fs.Position = 0x3C;
					int pe = br.ReadInt32();
					fs.Position = pe;
					if (br.ReadUInt32() != 0x00004550)
					{
						return "x64";
					}
					ushort machine = br.ReadUInt16();
					if (machine == 0x8664) { return "x64"; }
					if (machine == 0x014c) { return "x86"; }
					if (machine == 0xAA64) { return "arm64"; }
				}
			}
			catch
			{
			}
			return "x64";
		}

		private static string ReadReg(string keyName, string valueName)
		{
			try
			{
				object v = Microsoft.Win32.Registry.GetValue(keyName, valueName, null);
				return v as string;
			}
			catch
			{
				return null;
			}
		}

		private static void AddUnique(List<string> list, string path)
		{
			if (string.IsNullOrEmpty(path)) { return; }
			string p;
			try { p = Path.GetFullPath(path.Replace('/', '\\')).TrimEnd('\\'); } catch { return; }
			foreach (string e in list)
			{
				if (string.Equals(e, p, StringComparison.OrdinalIgnoreCase)) { return; }
			}
			list.Add(p);
		}

		// Steam 레지스트리·라이브러리 폴더를 뒤져 《활협전》 설치 폴더를 찾는다. 못 찾으면 "".
		public static string FindGameDir()
		{
			List<string> roots = new List<string>();
			AddUnique(roots, ReadReg(@"HKCU\Software\Valve\Steam", "SteamPath"));
			AddUnique(roots, ReadReg(@"HKLM\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"));
			AddUnique(roots, ReadReg(@"HKLM\SOFTWARE\Valve\Steam", "InstallPath"));
			AddUnique(roots, @"C:\Program Files (x86)\Steam");
			AddUnique(roots, @"C:\Program Files\Steam");

			List<string> libs = new List<string>();
			foreach (string root in roots)
			{
				AddUnique(libs, root);
				try
				{
					string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
					if (!File.Exists(vdf)) { continue; }
					string txt = File.ReadAllText(vdf);
					foreach (Match m in Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\""))
					{
						AddUnique(libs, m.Groups[1].Value.Replace("\\\\", "\\"));
					}
					// 아주 오래된 libraryfolders.vdf 형식: "1"  "D:\SteamLibrary"
					foreach (Match m in Regex.Matches(txt, "\"\\d+\"\\s+\"([A-Za-z]:[^\"]+)\""))
					{
						AddUnique(libs, m.Groups[1].Value.Replace("\\\\", "\\"));
					}
				}
				catch
				{
				}
			}

			foreach (string lib in libs)
			{
				try
				{
					string steamapps = Path.Combine(lib, "steamapps");
					string acf = Path.Combine(steamapps, "appmanifest_" + SteamAppId + ".acf");
					if (File.Exists(acf))
					{
						Match m = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"");
						if (m.Success)
						{
							string cand = Path.Combine(steamapps, "common", m.Groups[1].Value);
							if (DetectGame(cand) != null) { return Path.GetFullPath(cand); }
						}
					}
					string direct = Path.Combine(steamapps, @"common\LegendOfMortal");
					if (DetectGame(direct) != null) { return Path.GetFullPath(direct); }
					string common = Path.Combine(steamapps, "common");
					if (Directory.Exists(common))
					{
						foreach (string d in Directory.GetDirectories(common))
						{
							if (File.Exists(Path.Combine(d, "Mortal.exe")) && Directory.Exists(Path.Combine(d, "Mortal_Data")))
							{
								return Path.GetFullPath(d);
							}
						}
					}
				}
				catch
				{
				}
			}
			return "";
		}

		public static bool IsGameRunning(GameInfo gi)
		{
			if (gi == null) { return false; }
			try
			{
				string name = Path.GetFileNameWithoutExtension(gi.ExeName);
				return Process.GetProcessesByName(name).Length > 0;
			}
			catch
			{
				return false;
			}
		}

		// ── 다운로드·압축 해제 ─────────────────────────────────────────────

		public static string FetchText(string url)
		{
			HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
			req.UserAgent = "LOMChat-Setup/1.0";
			req.Accept = "application/vnd.github+json, text/html;q=0.9, */*;q=0.8";
			req.Timeout = 30000;
			req.ReadWriteTimeout = 30000;
			req.AllowAutoRedirect = true;
			using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
			using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
			{
				return sr.ReadToEnd();
			}
		}

		public static void DownloadFile(string url, string destPath, Action<long, long> progress)
		{
			string dir = Path.GetDirectoryName(destPath);
			if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
			HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
			req.UserAgent = "LOMChat-Setup/1.0";
			req.Timeout = 30000;
			req.ReadWriteTimeout = 60000;
			req.AllowAutoRedirect = true;
			using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
			using (Stream s = resp.GetResponseStream())
			using (FileStream fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				long total = resp.ContentLength;
				byte[] buf = new byte[65536];
				long done = 0;
				int n;
				while ((n = s.Read(buf, 0, buf.Length)) > 0)
				{
					fs.Write(buf, 0, n);
					done += n;
					if (progress != null) { progress(done, total); }
				}
			}
		}

		// zip 안의 상대 경로를 destDir 밖으로 빼돌리는 항목(zip-slip)을 막고, 기존 파일은 덮어쓴다.
		public static void ExtractZip(string zipPath, string destDir)
		{
			string root = Path.GetFullPath(destDir);
			if (!root.EndsWith("\\")) { root += "\\"; }
			using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
			using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Read))
			{
				foreach (ZipArchiveEntry e in za.Entries)
				{
					string rel = e.FullName.Replace('/', '\\');
					if (string.IsNullOrEmpty(rel)) { continue; }
					string full = Path.GetFullPath(Path.Combine(root, rel));
					if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("Invalid zip entry: " + e.FullName);
					}
					if (rel.EndsWith("\\"))
					{
						Directory.CreateDirectory(full);
						continue;
					}
					Directory.CreateDirectory(Path.GetDirectoryName(full));
					using (Stream es = e.Open())
					using (FileStream outFs = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None))
					{
						es.CopyTo(outFs);
					}
				}
			}
		}

		private static bool LooksLikePe(string path)
		{
			try
			{
				using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
				{
					return fs.Length > 2 && fs.ReadByte() == 0x4D && fs.ReadByte() == 0x5A; // "MZ"
				}
			}
			catch
			{
				return false;
			}
		}

		// ── BepInEx 최신 빌드 ──────────────────────────────────────────────

		// builds.bepinex.dev 페이지(최신 빌드가 위에 옴)에서 이 게임에 맞는 BepInEx zip 링크를 고른다.
		// 페이지를 못 받았거나 못 찾으면 알려진 최신 빌드로 떨어진다.
		public static string ResolveBepInExUrl(string pageHtml, string runtime, string arch)
		{
			string key = "BepInEx-Unity." + runtime + "-win-" + arch + "-";
			if (!string.IsNullOrEmpty(pageHtml))
			{
				foreach (Match m in Regex.Matches(pageHtml, "href=\"(/projects/[A-Za-z0-9_]+/\\d+/BepInEx-[^\"]+\\.zip)\""))
				{
					string href = m.Groups[1].Value;
					string file = Uri.UnescapeDataString(href.Substring(href.LastIndexOf('/') + 1));
					if (file.StartsWith(key, StringComparison.OrdinalIgnoreCase))
					{
						return BepInExBase + href;
					}
				}
			}
			return BepInExBase + "/projects/bepinex_be/" + string.Format(FallbackBuild, runtime, arch);
		}

		// BepInEx 6 (Unity Mono) 가 정상 설치되어 있는지.
		// BepInEx.Unity.Mono.dll 까지 요구한다 — IL2CPP용 BepInEx만 있어도 통과하면
		// LOMChat DLL을 넣어도 Mono 플러그인을 로드하지 못해 창이 안 뜬다.
		public static bool IsBepInExInstalled(string gameDir)
		{
			if (string.IsNullOrEmpty(gameDir)) { return false; }
			return File.Exists(Path.Combine(gameDir, @"BepInEx\core\BepInEx.Core.dll"))
				&& File.Exists(Path.Combine(gameDir, @"BepInEx\core\BepInEx.Unity.Mono.dll"))
				&& File.Exists(Path.Combine(gameDir, "winhttp.dll"))
				&& File.Exists(Path.Combine(gameDir, "doorstop_config.ini"));
		}

		private static bool HasBepInExArtifacts(string gameDir)
		{
			foreach (string name in BepInExRootItems)
			{
				string p = Path.Combine(gameDir, name);
				if (Directory.Exists(p) || File.Exists(p)) { return true; }
			}
			return false;
		}

		// BepInEx 5 등 다른 버전·손상된 설치가 있으면 게임 폴더 안에 백업해 두고 새로 설치한다.
		private static string BackupOldBepInEx(string gameDir, Action<string, string> log)
		{
			string baseName = "BepInEx_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
			string backupDir = Path.Combine(gameDir, baseName);
			int n = 2;
			while (Directory.Exists(backupDir))
			{
				backupDir = Path.Combine(gameDir, baseName + "_" + n);
				n++;
			}
			Directory.CreateDirectory(backupDir);
			foreach (string name in BepInExRootItems)
			{
				string p = Path.Combine(gameDir, name);
				string dest = Path.Combine(backupDir, name);
				if (Directory.Exists(p)) { Directory.Move(p, dest); }
				else if (File.Exists(p)) { File.Move(p, dest); }
			}
			log("bepinex_backup", Path.GetFileName(backupDir));
			return backupDir;
		}

		// BepInEx가 게임과 함께 띄우는 검은 콘솔 창(Logging.Console)을 끈다.
		// 새로 푼 BepInEx는 BepInEx.cfg 가 기본값(Enabled = true)이라 게임을 실행할 때마다 터미널 창이 함께 열린다.
		// 바꿨으면 true, 이미 꺼져 있었으면 false.
		public static bool DisableBepInExConsole(string gameDir)
		{
			string cfg = Path.Combine(gameDir, @"BepInEx\config\BepInEx.cfg");
			string dir = Path.GetDirectoryName(cfg);
			if (!Directory.Exists(dir)) { Directory.CreateDirectory(dir); }
			List<string> lines = new List<string>();
			if (File.Exists(cfg)) { lines.AddRange(File.ReadAllLines(cfg, Encoding.UTF8)); }
			int section = -1;
			for (int i = 0; i < lines.Count; i++)
			{
				string t = lines[i].Trim();
				if (t.StartsWith("[") && t.EndsWith("]"))
				{
					if (section >= 0) { break; } // 다음 섹션에 도달 → [Logging.Console] 끝
					if (string.Equals(t, "[Logging.Console]", StringComparison.OrdinalIgnoreCase)) { section = i; }
				}
				else if (section >= 0)
				{
					Match m = Regex.Match(lines[i], @"^\s*Enabled\s*=\s*(.*?)\s*$", RegexOptions.IgnoreCase);
					if (m.Success)
					{
						if (string.Equals(m.Groups[1].Value, "false", StringComparison.OrdinalIgnoreCase)) { return false; }
						lines[i] = "Enabled = false";
						WriteLines(cfg, lines);
						return true;
					}
				}
			}
			if (section >= 0)
			{
				lines.Insert(section + 1, "Enabled = false");
			}
			else
			{
				if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length != 0) { lines.Add(""); }
				lines.Add("[Logging.Console]");
				lines.Add("Enabled = false");
			}
			WriteLines(cfg, lines);
			return true;
		}

		private static void WriteLines(string path, List<string> lines)
		{
			File.WriteAllText(path, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
		}

		private static void RestoreBackup(string backupDir, string gameDir)
		{
			try
			{
				if (string.IsNullOrEmpty(backupDir) || !Directory.Exists(backupDir)) { return; }
				// 새로 풀린 파일이 남아 있으면 지우고 백업을 제자리로 돌린다.
				foreach (string name in BepInExRootItems)
				{
					string p = Path.Combine(gameDir, name);
					if (Directory.Exists(p)) { try { Directory.Delete(p, true); } catch { } }
					else if (File.Exists(p)) { try { File.Delete(p); } catch { } }
				}
				foreach (string name in BepInExRootItems)
				{
					string src = Path.Combine(backupDir, name);
					string dest = Path.Combine(gameDir, name);
					if (Directory.Exists(src)) { try { Directory.Move(src, dest); } catch { } }
					else if (File.Exists(src)) { try { File.Move(src, dest); } catch { } }
				}
				Directory.Delete(backupDir, true);
			}
			catch
			{
			}
		}

		// ── GitHub 최신 릴리스 ─────────────────────────────────────────────

		// /releases/latest 응답 JSON 에서 배포판 DLL(*_release.dll 우선) 자산을 고른다.
		public static ReleaseInfo ParseLatestRelease(string json)
		{
			if (string.IsNullOrEmpty(json)) { return null; }
			Match tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
			if (!tag.Success) { return null; }
			ReleaseInfo r = new ReleaseInfo();
			r.Tag = tag.Groups[1].Value;
			r.Version = r.Tag.TrimStart('v', 'V');
			string fbUrl = null;
			string fbName = null;
			foreach (Match m in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
			{
				string url = m.Groups[1].Value;
				string name = Path.GetFileName(Uri.UnescapeDataString(url));
				if (!name.StartsWith("LOMChat_", StringComparison.OrdinalIgnoreCase)) { continue; }
				if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) { continue; }
				if (name.EndsWith("_release.dll", StringComparison.OrdinalIgnoreCase))
				{
					r.AssetName = name;
					r.AssetUrl = url;
					return r;
				}
				if (fbUrl == null) { fbUrl = url; fbName = name; }
			}
			if (fbUrl != null)
			{
				r.AssetName = fbName;
				r.AssetUrl = fbUrl;
				return r;
			}
			return null;
		}

		// ── 전체 설치 ──────────────────────────────────────────────────────

		// log(key, arg): 진행 메시지 키. progress: -1 = 진행률 표시 불가(마퀴), 0~100 = 퍼센트.
		// 성공하면 설치된 LOMChat 버전 문자열을 돌려준다.
		public static string Install(string gameDir, Action<string, string> log, Action<int> progress)
		{
			if (log == null) { log = delegate(string k, string a) { }; }
			if (progress == null) { progress = delegate(int p) { }; }
			GameInfo gi = DetectGame(gameDir);
			if (gi == null) { throw new SetupException("NOT_GAME"); }
			if (IsGameRunning(gi)) { throw new SetupException("GAME_RUNNING"); }

			string tempDir = Path.Combine(Path.GetTempPath(), "LOMChatSetup");
			try
			{
				if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, true); }
			}
			catch
			{
			}
			Directory.CreateDirectory(tempDir);
			try
			{
				// 1) BepInEx — 없을 때만 최신 빌드를 받아 게임 루트에 푼다.
				if (IsBepInExInstalled(gi.GameDir))
				{
					log("bepinex_skip", null);
				}
				else
				{
					string backupDir = null;
					if (HasBepInExArtifacts(gi.GameDir))
					{
						try
						{
							backupDir = BackupOldBepInEx(gi.GameDir, log);
						}
						catch (Exception ex)
						{
							throw new SetupException("BEPINEX_FAIL", ex.Message);
						}
					}
					try
					{
						progress(-1);
						string page = null;
						try
						{
							page = FetchText(BepInExPageUrl);
						}
						catch
						{
							log("bepinex_page_fail", null);
						}
						string url = ResolveBepInExUrl(page, gi.Runtime, gi.Arch);
						string fileName = Path.GetFileName(Uri.UnescapeDataString(url));
						log("bepinex_download", fileName);
						string zip = Path.Combine(tempDir, "bepinex.zip");
						try
						{
							DownloadFile(url, zip, delegate(long d, long t) { if (t > 0) { progress((int)Math.Min(100, d * 100 / t)); } });
						}
						catch (Exception ex)
						{
							throw new SetupException("ERR_NETWORK", ex.Message);
						}
						progress(-1);
						log("bepinex_extract", null);
						try
						{
							ExtractZip(zip, gi.GameDir);
						}
						catch (Exception ex)
						{
							throw new SetupException("BEPINEX_FAIL", ex.Message);
						}
						if (!IsBepInExInstalled(gi.GameDir))
						{
							throw new SetupException("BEPINEX_FAIL");
						}
						log("bepinex_done", null);
					}
					catch
					{
						RestoreBackup(backupDir, gi.GameDir);
						throw;
					}
				}

				// 1-b) BepInEx 검은 콘솔 창이 게임과 함께 뜨지 않게 BepInEx.cfg 를 고친다.
				try
				{
					if (DisableBepInExConsole(gi.GameDir)) { log("bepinex_console_off", null); }
				}
				catch
				{
				}

				// 2) LOMChat 최신 릴리스 DLL
				progress(-1);
				log("lomchat_check", null);
				string api = ApiUrl;
				string json;
				try
				{
					json = FetchText(api);
				}
				catch (WebException ex)
				{
					HttpWebResponse resp = ex.Response as HttpWebResponse;
					if (resp != null && resp.StatusCode == HttpStatusCode.NotFound)
					{
						throw new SetupException("NO_RELEASE");
					}
					throw new SetupException("ERR_NETWORK", ex.Message);
				}
				catch (Exception ex)
				{
					throw new SetupException("ERR_NETWORK", ex.Message);
				}
				ReleaseInfo rel = ParseLatestRelease(json);
				if (rel == null)
				{
					throw new SetupException("NO_RELEASE");
				}
				string tmpDll = Path.Combine(tempDir, "LOMChat.new");
				log("lomchat_download", rel.Version);
				try
				{
					DownloadFile(rel.AssetUrl, tmpDll, delegate(long d, long t) { if (t > 0) { progress((int)Math.Min(100, d * 100 / t)); } });
				}
				catch (Exception ex)
				{
					throw new SetupException("ERR_NETWORK", ex.Message);
				}
				FileInfo fi = new FileInfo(tmpDll);
				if (!fi.Exists || fi.Length < 100000 || !LooksLikePe(tmpDll))
				{
					throw new SetupException("BAD_DLL");
				}
				log("lomchat_install", rel.AssetName);
				try
				{
					string pluginDir = Path.Combine(gi.GameDir, @"BepInEx\plugins");
					Directory.CreateDirectory(pluginDir);
					// 같은 GUID 의 옛 DLL이 남아 있으면 BepInEx가 옛 버전을 로드할 수 있으므로 전부 치운다.
					foreach (string old in Directory.GetFiles(pluginDir, "LOMChat_*.dll"))
					{
						File.Delete(old);
					}
					File.Copy(tmpDll, Path.Combine(pluginDir, rel.AssetName), true);
				}
				catch (Exception ex)
				{
					throw new SetupException("INSTALL_FAIL", ex.Message);
				}
				log("lomchat_done", rel.Version);
				progress(100);
				return rel.Version;
			}
			finally
			{
				try { Directory.Delete(tempDir, true); } catch { }
			}
		}
	}
}
