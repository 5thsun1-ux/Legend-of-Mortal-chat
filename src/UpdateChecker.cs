using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

// GitHub Releases 기반 업데이트 확인·자동 업데이트(사용자 승인 후에만).
// 저장소: https://github.com/5thsun1-ux/Legend-of-Mortal-chat (아직 미게시 — Releases가 생기면 자동으로 동작한다).
public static class UpdateChecker
{
	public const string Repo = "5thsun1-ux/Legend-of-Mortal-chat";
	private const string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";

	public sealed class Info
	{
		public string Tag;       // 예: v0.60.106
		public string Version;   // 예: 0.60.106
		public string Body;      // 릴리즈 노트
		public string AssetUrl;  // 다운로드 주소
		public string AssetName; // 예: LOMChat_0.60.106_release.dll
	}

	public static bool ReleaseBuild
	{
		get { return LOMChat.ChatPlugin.IsRelease; }
	}

	// 최신 릴리스 조회. 실패하면 null.
	public static Info FetchLatest()
	{
		try
		{
			string json = DownloadText(ApiUrl);
			if (string.IsNullOrEmpty(json))
			{
				return null;
			}
			string tag = JsonString(json, "tag_name");
			if (string.IsNullOrEmpty(tag))
			{
				return null;
			}
			Info info = new Info();
			info.Tag = tag;
			info.Version = tag.TrimStart('v', 'V');
			info.Body = JsonString(json, "body") ?? string.Empty;
			info.AssetUrl = PickAsset(json, releaseBuild: ReleaseBuild);
			info.AssetName = string.IsNullOrEmpty(info.AssetUrl) ? string.Empty : Path.GetFileName(info.AssetUrl);
			if (string.IsNullOrEmpty(info.AssetUrl))
			{
				return null;
			}
			return info;
		}
		catch
		{
			return null;
		}
	}

	// 배포판은 *_release.dll, 개발판은 일반 LOMChat_*.dll 을 우선 고른다.
	private static string PickAsset(string json, bool releaseBuild)
	{
		MatchCollection matches = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"");
		string fallback = string.Empty;
		foreach (Match m in matches)
		{
			string url = m.Groups[1].Value;
			string name = Path.GetFileName(url);
			if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (releaseBuild && name.IndexOf("_release.dll", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return url;
			}
			if (!releaseBuild && name.IndexOf("_release.dll", StringComparison.OrdinalIgnoreCase) < 0)
			{
				return url;
			}
			if (string.IsNullOrEmpty(fallback))
			{
				fallback = url;
			}
		}
		return fallback;
	}

	// 버전 비교: 0.60.106 > 0.60.99 처럼 숫자 단위 비교. newer면 양수.
	public static int CompareVersions(string a, string b)
	{
		string[] pa = (a ?? string.Empty).TrimStart('v', 'V').Split('.');
		string[] pb = (b ?? string.Empty).TrimStart('v', 'V').Split('.');
		int n = Math.Max(pa.Length, pb.Length);
		for (int i = 0; i < n; i++)
		{
			int va = (i < pa.Length) ? ParseNum(pa[i]) : 0;
			int vb = (i < pb.Length) ? ParseNum(pb[i]) : 0;
			if (va != vb)
			{
				return va - vb;
			}
		}
		return 0;
	}

	private static int ParseNum(string s)
	{
		int v;
		return int.TryParse(s, out v) ? v : 0;
	}

	private static string JsonString(string json, string key)
	{
		Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
		if (!m.Success)
		{
			return null;
		}
		return m.Groups[1].Value.Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\");
	}

	private static string DownloadText(string url)
	{
		using (WebClient wc = new WebClient())
		{
			wc.Headers["User-Agent"] = "LOMChat-Updater";
			wc.Headers["Accept"] = "application/vnd.github+json";
			return wc.DownloadString(url);
		}
	}

	// 승인 후: DLL을 임시 폴더에 받아 검증하고, 게임 종료 후 교체·재시작하는 배치로 넘긴다.
	// currentPath = 지금 실행 중인 DLL 경로(plugins\LOMChat_*.dll). 게임이 잠금을 놓을 때까지 기다렸다가
	// 구버전을 .old 로 옮기고, 새 DLL을 복사한 뒤, 같은 채널의 다른 구버전 DLL을 모두 지운다.
	// 성공하면 true. 실패하면 false(기존 파일은 그대로).
	public static bool DownloadAndScheduleInstall(Info info, string destPath, string currentPath)
	{
		if (info == null || string.IsNullOrEmpty(info.AssetUrl) || string.IsNullOrEmpty(destPath))
		{
			return false;
		}
		string tmpDir = Path.Combine(Path.GetTempPath(), "LOMChatUpdate");
		try
		{
			Directory.CreateDirectory(tmpDir);
			string safeVer = Regex.Replace(string.IsNullOrEmpty(info.Version) ? "new" : info.Version, "[^0-9A-Za-z._-]", "_");
			string tmpDll = Path.Combine(tmpDir, "LOMChat_" + safeVer + ".new");
			using (WebClient wc = new WebClient())
			{
				wc.Headers["User-Agent"] = "LOMChat-Updater";
				wc.DownloadFile(info.AssetUrl, tmpDll);
			}
			FileInfo fi = new FileInfo(tmpDll);
			if (!fi.Exists || fi.Length < 100000)
			{
				TryDelete(tmpDll);
				return false;
			}
			string batchPath = Path.Combine(tmpDir, "install_" + safeVer + ".bat");
			// Encoding.Default (ANSI) — cmd.exe 는 UTF-8 BOM 없는 .bat 의 비ASCII 경로를 읽지 못한다.
			File.WriteAllText(batchPath, BuildInstallBatch(tmpDll, destPath, currentPath), Encoding.Default);
			ProcessStartInfo psi = new ProcessStartInfo(batchPath);
			psi.UseShellExecute = true;
			psi.CreateNoWindow = true;
			psi.WindowStyle = ProcessWindowStyle.Hidden;
			Process.Start(psi);
			return true;
		}
		catch
		{
			return false;
		}
	}

	// 게임 종료 후 실행되는 교체 배치 본문.
	// 1) 현재 DLL을 .old 로 옮길 수 있을 때까지 기다린다(= 게임이 DLL 잠금을 놓을 때까지).
	// 2) 새 DLL을 destPath 로 복사한다(실패 시 재시도, 실패하면 .old 복원).
	// 3) 같은 채널의 다른 구버전 DLL을 지우고(.old 포함), 게임을 다시 시작한다.
	internal static string BuildInstallBatch(string newDll, string destPath, string currentPath, string restartCommand = null)
	{
		string destName = Path.GetFileName(destPath);
		string pluginDir = Path.GetDirectoryName(destPath) ?? string.Empty;
		bool releaseBuild = destName.IndexOf("_release.dll", StringComparison.OrdinalIgnoreCase) >= 0;
		string oldPath = string.IsNullOrEmpty(currentPath) ? destPath : currentPath;
		string oldBackup = oldPath + ".old";
		if (string.IsNullOrEmpty(restartCommand))
		{
			restartCommand = "start \"\" \"steam://rungameid/1859910\"";
		}
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("@echo off");
		sb.AppendLine("setlocal EnableExtensions");
		sb.AppendLine("set \"NEW=" + newDll + "\"");
		sb.AppendLine("set \"DEST=" + destPath + "\"");
		sb.AppendLine("set \"OLDFILE=" + oldPath + "\"");
		sb.AppendLine("set \"OLDBACK=" + oldBackup + "\"");
		sb.AppendLine("set \"PLUGDIR=" + pluginDir + "\"");
		sb.AppendLine("set /a tries=0");
		// 1) 게임이 DLL 잠금을 놓을 때까지 기다린다: 구버전 DLL을 .old 로 옮긴다(로드 중이면 실패).
		sb.AppendLine(":waitunlock");
		sb.AppendLine("if not exist \"%OLDFILE%\" goto moved");
		sb.AppendLine("move /Y \"%OLDFILE%\" \"%OLDBACK%\" >nul 2>&1");
		sb.AppendLine("if not errorlevel 1 goto moved");
		sb.AppendLine("set /a tries+=1");
		sb.AppendLine("if %tries% geq 180 goto failed");
		sb.AppendLine("ping -n 2 127.0.0.1 >nul");
		sb.AppendLine("goto waitunlock");
		// 2) 새 DLL 복사(실패하면 잠시 후 재시도)
		sb.AppendLine(":moved");
		sb.AppendLine("copy /Y \"%NEW%\" \"%DEST%\" >nul 2>&1");
		sb.AppendLine("if not errorlevel 1 goto copied");
		sb.AppendLine("set /a tries+=1");
		sb.AppendLine("if %tries% geq 240 goto restore");
		sb.AppendLine("ping -n 2 127.0.0.1 >nul");
		sb.AppendLine("goto moved");
		// 3) 복사 성공: .old 정리 + 같은 채널의 다른 구버전 DLL 제거 + 게임 재시작
		sb.AppendLine(":copied");
		sb.AppendLine("if not exist \"%DEST%\" goto restore");
		sb.AppendLine("del /Q \"%OLDBACK%\" >nul 2>&1");
		if (releaseBuild)
		{
			sb.AppendLine("for %%F in (\"%PLUGDIR%\\LOMChat_*_release.dll\") do if /I not \"%%~nxF\"==\"" + destName + "\" del /Q \"%%~fF\" >nul 2>&1");
		}
		else
		{
			sb.AppendLine("for /f \"delims=\" %%F in ('dir /b \"%PLUGDIR%\\LOMChat_*.dll\" 2^>nul ^| findstr /V /I /E /C:\"_release.dll\"') do if /I not \"%%~nxF\"==\"" + destName + "\" del /Q \"%PLUGDIR%\\%%F\" >nul 2>&1");
		}
		sb.AppendLine("del /Q \"%NEW%\" >nul 2>&1");
		sb.AppendLine(restartCommand);
		sb.AppendLine("exit /b 0");
		// 실패 시: 옮겨 둔 구버전을 제자리로 되돌린다.
		sb.AppendLine(":restore");
		sb.AppendLine("if exist \"%OLDBACK%\" if not exist \"%OLDFILE%\" move /Y \"%OLDBACK%\" \"%OLDFILE%\" >nul 2>&1");
		sb.AppendLine(":failed");
		sb.AppendLine("del /Q \"%NEW%\" >nul 2>&1");
		sb.AppendLine("exit /b 1");
		return sb.ToString();
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}
}
