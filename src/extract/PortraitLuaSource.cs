using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LOMExtract;

// Lua 대본 전수 조사 — setcharacter/GetPortrait 호출에서 화자별 초상(표정→주소)을 뽑는다.
//   StoryCharacterConfig는 타이틀 화면에서 로드되지 않아 PortraitSource가 0건을 주는 경우가 많다.
//   Lua는 스토리 추출로 이미 디스크에 있으므로, 타이틀 화면에서도 지목 지도를 채울 수 있다.
//   전수 확인(2026-12-21): GetPortrait의 폴더 인자는 항상 화자 id와 같다(72,669건 전수 일치).
internal static class PortraitLuaSource
{
	private static readonly Regex LoadRe = new Regex("characters\\.LoadCharacterPortrait\\(\"([^\"]+)\",\\s*\"([^\"]+)\"\\)", RegexOptions.Compiled);
	private static readonly Regex SetPortraitRe = new Regex("setcharacter\\(characters\\.Get\\(\"([^\"]+)\",\\s*characters\\.GetPortrait\\(\"([^\"]+)\",\\s*\"([^\"]+)\"\\)\\)", RegexOptions.Compiled);
	private static readonly Regex SetGetRe = new Regex("setcharacter\\(characters\\.Get\\(\"([^\"]+)\"\\)\\)", RegexOptions.Compiled);
	// stage.show{character=characters.Get("id"), portrait=characters.GetPortrait("folder", "mood"), ...}
	private static readonly Regex StageShowRe = new Regex("character\\s*=\\s*characters\\.Get\\(\"([^\"]+)\".*?portrait\\s*=\\s*characters\\.GetPortrait\\(\"([^\"]+)\",\\s*\"([^\"]+)\"\\)", RegexOptions.Compiled);
	private const string Root = "Assets/__Project/Images/Characters/";

	internal static int WriteFromLua(string root)
	{
		string dir = Path.Combine(Path.Combine(root, "story"), "lua");
		Dictionary<string, Dictionary<string, string>> truth = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
		if (Directory.Exists(dir))
		{
			foreach (string file in Directory.GetFiles(dir, "*.lua"))
			{
				string text;
				try
				{
					text = File.ReadAllText(file, Encoding.UTF8);
				}
				catch
				{
					continue;
				}
				Dictionary<string, string> last = new Dictionary<string, string>(StringComparer.Ordinal);
				foreach (string raw in text.Split('\n'))
				{
					string line = raw.Trim();
					Match m = LoadRe.Match(line);
					if (m.Success)
					{
						last[m.Groups[1].Value] = m.Groups[2].Value;
						continue;
					}
					m = SetPortraitRe.Match(line);
					if (m.Success)
					{
						Add(truth, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
						last[m.Groups[1].Value] = m.Groups[3].Value;
						continue;
					}
					m = StageShowRe.Match(line);
					if (m.Success)
					{
						Add(truth, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
						last[m.Groups[1].Value] = m.Groups[3].Value;
						continue;
					}
					m = SetGetRe.Match(line);
					if (m.Success)
					{
						string mood;
						if (last.TryGetValue(m.Groups[1].Value, out mood))
						{
							Add(truth, m.Groups[1].Value, m.Groups[1].Value, mood); // 폴더 == id(전수 확인)
						}
					}
				}
			}
		}
		List<string[]> rows = new List<string[]>();
		foreach (KeyValuePair<string, Dictionary<string, string>> kv in truth)
		{
			foreach (KeyValuePair<string, string> mm in kv.Value)
			{
				rows.Add(new string[3] { kv.Key, mm.Key, mm.Value });
			}
		}
		Pack.WriteRows(Path.Combine(root, "portraits.tsv"), rows, "id\t표정\t주소");
		Pack.WriteRows(Path.Combine(root, "portraits.txt"), rows, "id\t표정\t주소");
		return rows.Count;
	}

	private static void Add(Dictionary<string, Dictionary<string, string>> truth, string id, string folder, string mood)
	{
		if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(mood))
		{
			return;
		}
		Dictionary<string, string> moods;
		if (!truth.TryGetValue(id, out moods))
		{
			moods = new Dictionary<string, string>(StringComparer.Ordinal);
			truth[id] = moods;
		}
		if (!moods.ContainsKey(mood))
		{
			moods[mood] = Root + folder + "/" + mood + ".png";
		}
	}
}
