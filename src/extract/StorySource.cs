using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class StorySource
{
	private static readonly Regex StoryTextCall = new Regex("GetStoryText\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.Compiled);

	private static readonly Regex NextScript = new Regex("luamanager\\s*\\.\\s*(?:SetNextScript|SetCurrentStoryScript)\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.Compiled);

	internal readonly List<KeyValuePair<string, string>> DialogueKeys = new List<KeyValuePair<string, string>>();

	internal readonly List<string[]> ScriptIndex = new List<string[]>();

	internal readonly List<string> Diag = new List<string>();

	internal int AssetCount;

	internal readonly Dictionary<string, List<string[]>> LinesByChar = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);

	internal readonly Dictionary<string, HashSet<string>> Expressions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

	internal int AttributedLines;

	internal readonly List<string[]> MenuRows = new List<string[]>();

	internal readonly HashSet<string> IndexKeys = new HashSet<string>(StringComparer.Ordinal);

	internal readonly HashSet<string> MenuKeys = new HashSet<string>(StringComparer.Ordinal);

	internal readonly List<string[]> ChoiceRows = new List<string[]>();

	internal readonly List<string[]> IndexRows = new List<string[]>();

	private static readonly Regex SetCharPortrait = new Regex("setcharacter\\(\\s*characters\\s*\\.\\s*Get\\(\\s*\"([^\"]+)\"\\s*\\)\\s*(?:,\\s*characters\\s*\\.\\s*GetPortrait\\(\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"\\s*\\))?", RegexOptions.Compiled);

	private static readonly Regex SetCharPlain = new Regex("setcharacter\\(\\s*([A-Za-z_][A-Za-z0-9_]*)\\s*\\)", RegexOptions.Compiled);

	private static readonly Regex MenuEntry = new Regex("[\"']([A-Za-z_]+)\\+([A-Za-z0-9_]+)\\+\\d+\\+\\d+[\"']", RegexOptions.Compiled);

	private static readonly Regex IndexComment = new Regex("--\\s*index\\s*:\\s*([A-Za-z0-9_]+)", RegexOptions.Compiled);

	private static readonly Regex OptionEntry = new Regex("([A-Za-z_][A-Za-z0-9_]*)\\s*\\[\\s*(\\d+)\\s*\\]\\s*=\\s*\"([A-Za-z0-9_]+)\"", RegexOptions.Compiled);

	private static readonly Regex CharAny = new Regex("characters\\s*\\.\\s*(?:Get|LoadCharacterAsset|Focus)\\(\\s*\"([^\"]+)\"", RegexOptions.Compiled);

	private static readonly Regex PortraitCall = new Regex("GetPortrait\\(\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"\\s*\\)", RegexOptions.Compiled);

	private static readonly string[] Paths = new string[3] { "story/chinesetraditional", "story/chinesesimplified", "story/korean" };

	internal IEnumerator Read(IExtractHost host, string outDir, Dictionary<string, string> texts)
	{
		TextAsset[] best = null;
		string bestPath = null;
		for (int p = 0; p < Paths.Length; p++)
		{
			host.SetProgress("스크립트 로드 " + Paths[p]);
			yield return null;
			TextAsset[] arr = LoadAllTextAssets(Paths[p]);
			Diag.Add(Paths[p] + " → " + ((arr != null) ? arr.Length : 0) + "개");
			if (arr != null && arr.Length > 0 && (best == null || arr.Length > best.Length))
			{
				best = arr;
				bestPath = Paths[p];
			}
		}
		if (best == null)
		{
			Diag.Add("스토리 스크립트를 하나도 못 찾음");
			yield break;
		}
		AssetCount = best.Length;
		Diag.Add("선택 " + bestPath + " · " + best.Length + "개");
		Pack.Dir(outDir, "lua");
		HashSet<string> seenKeys = new HashSet<string>(StringComparer.Ordinal);
		int withText = 0;
		for (int i = 0; i < best.Length; i++)
		{
			TextAsset ta = best[i];
			if ((Object)(object)ta == (Object)null)
			{
				continue;
			}
			string name = ((Object)ta).name;
			string text = ta.text ?? string.Empty;
			Pack.WriteText(Path.Combine(outDir, "lua", Pack.SafeName(name) + ".lua"), text);
			ScriptIndex.Add(new string[3]
			{
				name,
				text.Length.ToString(),
				Pack.Hash(text)
			});
			try
			{
				MatchCollection matchCollection = StoryTextCall.Matches(text);
				for (int j = 0; j < matchCollection.Count; j++)
				{
					string value = matchCollection[j].Groups[1].Value;
					if (seenKeys.Add(value))
					{
						DialogueKeys.Add(new KeyValuePair<string, string>(value, name));
					}
				}
			}
			catch (Exception ex)
			{
				GameBridge.Fail("대사 키 " + name, ex);
			}
			try
			{
				ParseSpeakers(name, text, texts);
			}
			catch (Exception ex2)
			{
				GameBridge.Fail("화자 파싱 " + name, ex2);
			}
			try
			{
				ParseMenu(name, text, texts);
			}
			catch (Exception ex3)
			{
				GameBridge.Fail("메뉴 파싱 " + name, ex3);
			}
			if (i % 25 == 0)
			{
				host.SetProgress("스크립트 " + i + "/" + best.Length);
				yield return null;
			}
		}
		List<string[]> join = new List<string[]>();
		for (int k = 0; k < DialogueKeys.Count; k++)
		{
			string key = DialogueKeys[k].Key;
			string script = DialogueKeys[k].Value;
			string body = null;
			bool found = texts?.TryGetValue("Story/" + key, out body) ?? false;
			if (found && !string.IsNullOrEmpty(body))
			{
				withText++;
			}
			join.Add(new string[3]
			{
				key,
				(!found) ? string.Empty : body,
				script
			});
			if (k % 2000 == 0)
			{
				yield return null;
			}
		}
		Pack.WriteRows(Path.Combine(outDir, "dialogue.tsv"), join, "key\t본문\t스크립트");
		Pack.WriteRows(Path.Combine(outDir, "scripts.tsv"), ScriptIndex, "이름\t코드 길이\t앞부분");
		Pack.Dir(outDir, "lines");
		List<string[]> byChar = new List<string[]>();
		int charFiles = 0;
		foreach (KeyValuePair<string, List<string[]>> item in LinesByChar)
		{
			Pack.WriteRows(Path.Combine(outDir, "lines", Pack.SafeName(item.Key) + ".tsv"), item.Value, "key\t본문\t스크립트");
			for (int l = 0; l < item.Value.Count; l++)
			{
				byChar.Add(new string[4]
				{
					item.Key,
					item.Value[l][0],
					item.Value[l][1],
					item.Value[l][2]
				});
			}
			charFiles++;
		}
		Pack.WriteRows(Path.Combine(outDir, "dialogue_by_character.tsv"), byChar, "화자\tkey\t본문\t스크립트");
		List<string[]> exprRows = new List<string[]>();
		foreach (KeyValuePair<string, HashSet<string>> expression in Expressions)
		{
			foreach (string item2 in expression.Value)
			{
				exprRows.Add(new string[2] { expression.Key, item2 });
			}
		}
		Pack.WriteRows(Path.Combine(outDir, "expressions.tsv"), exprRows, "화자\t표정이름");
		int menuText = 0;
		for (int m = 0; m < MenuRows.Count; m++)
		{
			if (MenuRows[m][3].Length > 0)
			{
				menuText++;
			}
		}
		Pack.WriteRows(Path.Combine(outDir, "menu.tsv"), MenuRows, "스크립트\t종류\tkey\t본문\t상대");
		Pack.WriteRows(Path.Combine(outDir, "choice.tsv"), ChoiceRows, "스크립트\t세트\t번호\tkey\t본문");
		Pack.WriteRows(Path.Combine(outDir, "index_keys.tsv"), IndexRows, "스크립트\tkey\t본문");
		int choiceText = 0;
		for (int n = 0; n < ChoiceRows.Count; n++)
		{
			if (ChoiceRows[n][4].Length > 0)
			{
				choiceText++;
			}
		}
		int indexText = 0;
		for (int num = 0; num < IndexRows.Count; num++)
		{
			if (IndexRows[num][2].Length > 0)
			{
				indexText++;
			}
		}
		int indexOnly = 0;
		foreach (string indexKey in IndexKeys)
		{
			if (!seenKeys.Contains(indexKey) && !MenuKeys.Contains(indexKey))
			{
				indexOnly++;
			}
		}
		Diag.Add("대사 키 " + DialogueKeys.Count + " · 본문 확보 " + withText);
		Diag.Add("화자 부여 " + AttributedLines + "줄 · 캐릭터 " + charFiles + "명 파일");
		Diag.Add("표정 이름 " + exprRows.Count + "개 / 캐릭터 " + Expressions.Count + "명");
		Diag.Add("메뉴 키 " + MenuRows.Count + "개 · 본문 확보 " + menuText + " · --index 키 " + IndexKeys.Count + " (GetStoryText·메뉴에 없는 것 " + indexOnly + ")");
		Diag.Add("선택지 항목 " + ChoiceRows.Count + "개 · 본문 확보 " + choiceText + " · --index 본문 확보 " + indexText + "/" + IndexRows.Count);
		yield return null;
	}

	private void ParseMenu(string script, string text, Dictionary<string, string> texts)
	{
		string text2 = null;
		MatchCollection matchCollection = CharAny.Matches(text);
		for (int i = 0; i < matchCollection.Count; i++)
		{
			string text3 = matchCollection[i].Groups[1].Value.Trim();
			if (text3.Length != 0)
			{
				text2 = text3;
				break;
			}
		}
		MatchCollection matchCollection2 = MenuEntry.Matches(text);
		for (int j = 0; j < matchCollection2.Count; j++)
		{
			string value = matchCollection2[j].Groups[1].Value;
			string value2 = matchCollection2[j].Groups[2].Value;
			if (MenuKeys.Add(value2))
			{
				string value3 = null;
				texts?.TryGetValue("Story/" + value2, out value3);
				MenuRows.Add(new string[5]
				{
					script,
					value,
					value2,
					value3 ?? string.Empty,
					text2 ?? string.Empty
				});
			}
		}
		MatchCollection matchCollection3 = OptionEntry.Matches(text);
		for (int k = 0; k < matchCollection3.Count; k++)
		{
			string value4 = matchCollection3[k].Groups[1].Value;
			if (value4.IndexOf("option", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				string value5 = matchCollection3[k].Groups[2].Value;
				string value6 = matchCollection3[k].Groups[3].Value;
				if (value6.Length >= 5)
				{
					string value7 = null;
					texts?.TryGetValue("Story/" + value6, out value7);
					ChoiceRows.Add(new string[5]
					{
						script,
						value4,
						value5,
						value6,
						value7 ?? string.Empty
					});
					MenuKeys.Add(value6);
				}
			}
		}
		MatchCollection matchCollection4 = IndexComment.Matches(text);
		for (int l = 0; l < matchCollection4.Count; l++)
		{
			string value8 = matchCollection4[l].Groups[1].Value;
			if (IndexKeys.Add(value8))
			{
				string value9 = null;
				texts?.TryGetValue("Story/" + value8, out value9);
				IndexRows.Add(new string[3]
				{
					script,
					value8,
					value9 ?? string.Empty
				});
			}
		}
	}

	private void ParseSpeakers(string script, string text, Dictionary<string, string> texts)
	{
		string text2 = null;
		string[] array = text.Split('\n');
		foreach (string input in array)
		{
			MatchCollection matchCollection = PortraitCall.Matches(input);
			for (int j = 0; j < matchCollection.Count; j++)
			{
				string text3 = matchCollection[j].Groups[1].Value.Trim();
				string text4 = matchCollection[j].Groups[2].Value.Trim();
				if (text3.Length != 0 && text4.Length != 0)
				{
					if (!Expressions.TryGetValue(text3, out var value))
					{
						value = new HashSet<string>(StringComparer.Ordinal);
						Expressions[text3] = value;
					}
					value.Add(text4);
				}
			}
			Match match = SetCharPortrait.Match(input);
			if (match.Success)
			{
				text2 = match.Groups[1].Value;
			}
			else
			{
				Match match2 = SetCharPlain.Match(input);
				if (match2.Success)
				{
					string value2 = match2.Groups[1].Value;
					text2 = ((!(value2 != "characters") || !(value2 != "narrative")) ? "narrative" : value2);
				}
			}
			MatchCollection matchCollection2 = StoryTextCall.Matches(input);
			for (int k = 0; k < matchCollection2.Count; k++)
			{
				string value3 = matchCollection2[k].Groups[1].Value;
				if (!string.IsNullOrEmpty(text2))
				{
					string value4 = null;
					texts?.TryGetValue("Story/" + value3, out value4);
					if (value4 == null)
					{
						value4 = string.Empty;
					}
					if (!LinesByChar.TryGetValue(text2, out var value5))
					{
						value5 = new List<string[]>();
						LinesByChar[text2] = value5;
					}
					value5.Add(new string[3] { value3, value4, script });
					AttributedLines++;
				}
			}
		}
	}

	private static TextAsset[] LoadAllTextAssets(string path)
	{
		try
		{
			MethodInfo[] methods = typeof(Resources).GetMethods(BindingFlags.Static | BindingFlags.Public);
			MethodInfo methodInfo = null;
			foreach (MethodInfo methodInfo2 in methods)
			{
				if (!(methodInfo2.Name != "LoadAll") && methodInfo2.IsGenericMethodDefinition && methodInfo2.GetGenericArguments().Length == 1)
				{
					ParameterInfo[] parameters = methodInfo2.GetParameters();
					if (parameters.Length == 1 && !(parameters[0].ParameterType != typeof(string)))
					{
						methodInfo = methodInfo2;
						break;
					}
				}
			}
			if (methodInfo == null)
			{
				GameBridge.Note("LoadAll<T>(string) 오버로드를 못 찾음");
				return null;
			}
			MethodInfo methodInfo3 = methodInfo.MakeGenericMethod(typeof(TextAsset));
			if (!(methodInfo3.Invoke(null, new object[1] { path }) is Array array))
			{
				return null;
			}
			TextAsset[] array2 = (TextAsset[])(object)new TextAsset[array.Length];
			for (int j = 0; j < array.Length; j++)
			{
				ref TextAsset reference = ref array2[j];
				object value = array.GetValue(j);
				reference = (TextAsset)((value is TextAsset) ? value : null);
			}
			return array2;
		}
		catch (Exception ex)
		{
			GameBridge.Fail("LoadAll<TextAsset> " + path, ex);
			return null;
		}
	}

	internal string Report()
	{
		return string.Join(" / ", Diag.ToArray());
	}
}
