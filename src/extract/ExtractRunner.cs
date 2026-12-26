using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal static class ExtractRunner
{
	internal static IEnumerator Run(IExtractHost host, ExtractOptions opt)
	{
		DateTime started = DateTime.Now;
		List<string> log = new List<string>();
		List<string> failures = new List<string>();
		string root = opt.Root;
		Pack.Dir(root, "persona");
		Pack.Dir(root, "lean");
		Pack.Dir(root, "enums");
		Pack.Dir(root, "report");
		string gameVersion = string.Empty;
		try
		{
			gameVersion = Application.version;
		}
		catch
		{
		}
		EnumSource enums = null;
		if (opt.Enums)
		{
			host.SetProgress("캐릭터 id 공간(enum) 읽기");
			enums = new EnumSource();
			enums.Read();
			log.Add("[enum] " + enums.Report().Replace("\n", " "));
			List<string[]> rows = new List<string[]>();
			for (int i = 0; i < enums.Rows.Count; i++)
			{
				rows.Add(new string[3]
				{
					enums.Rows[i].Enum,
					enums.Rows[i].Id,
					enums.Rows[i].Member
				});
			}
			Pack.WriteRows(Path.Combine(root, "enums", "characters.tsv"), rows, "enum\tid\t멤버");
			yield return null;
		}
		AssetSource assets = null;
		if (opt.Portraits || opt.Assets)
		{
			host.SetProgress("로드된 에셋 인벤토리");
			assets = new AssetSource();
			assets.Scan();
			log.Add("[assets] " + assets.Report().Replace("\n", " "));
			Pack.WriteRows(Path.Combine(root, "report", "assets.tsv"), assets.Inventory, "타입\t개수\t예시 이름");
			if (assets.AddressEntries.Count > 0)
			{
				Pack.WriteRows(Path.Combine(root, "addressables.tsv"), assets.AddressEntries, "주소키\t경로\t언어");
			}
			yield return null;
		}
		PortraitSource portraits = null;
		if (opt.Portraits)
		{
			host.SetProgress("초상화·표정 카탈로그");
			portraits = new PortraitSource();
			portraits.Read();
			if (portraits.Rows.Count == 0 && assets != null && assets.CharacterData.Count > 0)
			{
				portraits.ReadFrom(assets.CharacterData);
			}
			log.Add("[portraits] " + portraits.Report().Replace("\n", " "));
			List<string[]> rows2 = new List<string[]>();
			for (int j = 0; j < portraits.Rows.Count; j++)
			{
				rows2.Add(new string[3]
				{
					portraits.Rows[j].Id,
					portraits.Rows[j].Expr,
					portraits.Rows[j].Address
				});
			}
			Pack.WriteRows(Path.Combine(root, "portraits.tsv"), rows2, "id\t표정\t주소");
			Pack.WriteRows(Path.Combine(root, "portraits.txt"), rows2, "id\t표정\t주소"); // Portraits.LoadTruth가 읽는 이름
			yield return null;
		}
		LeanSource lean = new LeanSource();
		Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
		string leanLang = string.Empty;
		string leanMethod = string.Empty;
		Type mgrType = GameBridge.FindType("Mortal.Core.LocalizationManager");
		if (mgrType == null)
		{
			mgrType = GameBridge.FindTypeBySimpleName("LocalizationManager");
		}
		object mgr = ((!(mgrType == null)) ? GameBridge.Instance(mgrType) : null);
		object resolver = ((mgr != null) ? GameBridge.Member(mgr, "LocaleResolver") : null);
		if (opt.Lean)
		{
			host.SetProgress("Lean 문구 테이블 탐색");
			lean.Locate();
			leanLang = lean.CurrentLanguage ?? string.Empty;
			for (int k = 0; k < lean.Diag.Count; k++)
			{
				log.Add("[lean] " + lean.Diag[k]);
			}
			yield return null;
			host.SetProgress("Lean 문구 덤프");
			int n = lean.Dump();
			leanMethod = lean.Method;
			foreach (KeyValuePair<string, string> text2 in lean.Texts)
			{
				texts[text2.Key] = text2.Value;
			}
			log.Add("[lean] 방식 " + ((leanMethod.Length != 0) ? leanMethod : "실패") + " · 문구 " + n + "건 · 언어 " + leanLang);
			yield return null;
			string langTag = ((!string.IsNullOrEmpty(leanLang)) ? Pack.SafeName(leanLang) : "current");
			WriteLean(root, langTag, lean);
			WriteLeanPrefixes(root, texts);
			if (opt.AllLanguages && texts.Count > 0)
			{
				List<string> langs = new List<string>();
				if (!string.IsNullOrEmpty(opt.ForcedLanguages))
				{
					string[] array = opt.ForcedLanguages.Split(',');
					for (int l = 0; l < array.Length; l++)
					{
						string text = array[l].Trim();
						if (text.Length > 0)
						{
							langs.Add(text);
						}
					}
				}
				for (int m = 0; m < lean.Languages.Count; m++)
				{
					langs.Add(lean.Languages[m]);
				}
				for (int num = 0; num < langs.Count && num < 8; num++)
				{
					string lang = langs[num];
					if (string.IsNullOrEmpty(lang) || (!string.IsNullOrEmpty(leanLang) && string.Compare(lang, leanLang, StringComparison.OrdinalIgnoreCase) == 0))
					{
						continue;
					}
					host.SetProgress("언어 전환 " + lang);
					if (!lean.SetLanguage(resolver, lang))
					{
						failures.Add("SetLang " + lang);
						continue;
					}
					yield return null;
					yield return null;
					LeanSource other = new LeanSource();
					other.Locate();
					int m2 = other.Dump();
					log.Add("[lean] 언어 " + lang + " → " + m2 + "건 (방식 " + other.Method + ")");
					if (m2 > 0)
					{
						WriteLean(root, Pack.SafeName(lang), other);
					}
					else
					{
						failures.Add("언어 " + lang + " 덤프 0건");
					}
				}
				if (!string.IsNullOrEmpty(leanLang))
				{
					lean.SetLanguage(resolver, leanLang);
				}
				yield return null;
			}
		}
		else
		{
			leanLang = string.Empty;
		}
		if (opt.Lean) // 0.60.8 — 일본어 모드는 문구를 표시 계층에서 치환하므로 게임 언어 테이블에 일본어가 안 잡힌다 → 메모리 사전을 반사 스캔
		{
			host.SetProgress("일본어 표 스캔(메모리)");
			ScanJapaneseVault(root, log);
			yield return null;
		}
		if (opt.Story && texts.Count > 0)
		{
			host.SetProgress("스토리 Lua 읽기");
			StorySource story = new StorySource();
			IEnumerator it = story.Read(host, Pack.Dir(root, "story"), texts);
			while (true)
			{
				bool moved;
				try
				{
					moved = it.MoveNext();
				}
				catch (Exception ex)
				{
					GameBridge.Fail("스토리 읽기", ex);
					break;
				}
				if (!moved)
				{
					break;
				}
				yield return it.Current;
			}
			log.Add("[story] " + story.Report());
			log.Add("[story] 스크립트 " + story.AssetCount + "개 · 대사 키 " + story.DialogueKeys.Count + "개");
		}
		else if (opt.Story)
		{
			log.Add("[story] 문구 테이블이 없어 건너뜀 (Lean 실패)");
		}
		if (opt.Portraits)
		{
			// Lua 전수 조사로 지목 지도 보충 — 타이틀 화면 추출에서 StoryCharacterConfig가 없어
			//   PortraitSource가 0건을 주는 경우를 메운다(대명사 계열도 자기 초상만 나오게).
			host.SetProgress("초상화 Lua 전수 조사");
			try
			{
				int n = PortraitLuaSource.WriteFromLua(root);
				log.Add("[portraits] Lua 전수 조사 " + n + "항목 → portraits.txt");
			}
			catch (Exception ex)
			{
				GameBridge.Fail("초상화 Lua 전수 조사", ex);
			}
			yield return null;
		}
		WorldSource world = null;
		if (opt.World)
		{
			host.SetProgress("월드 데이터(SO 필드·문구)");
			world = new WorldSource();
			yield return world.Read(host, root, texts);
			for (int num2 = 0; num2 < world.Diag.Count; num2++)
			{
				log.Add("[world] " + world.Diag[num2]);
			}
			yield return null;
		}
		PersonaSource persona = null;
		if (opt.Persona)
		{
			host.SetProgress("페르소나 조립");
			persona = new PersonaSource();
			persona.Build(texts, resolver, enums, portraits);
			log.Add("[persona] " + persona.Report().Replace("\n", " "));
			yield return null;
			host.SetProgress("페르소나 저장 " + persona.Records.Count + "명");
			int wrote = 0;
			for (int num3 = 0; num3 < persona.Records.Count; num3++)
			{
				PersonaRecord r = persona.Records[num3];
				if (r.HasData())
				{
					Pack.WriteText(Path.Combine(root, "persona", Pack.SafeName(r.Id) + ".json"), persona.ToJson(r));
					wrote++;
					if (num3 % 40 == 0)
					{
						yield return null;
					}
				}
			}
			log.Add("[persona] 파일 " + wrote + "개 저장");
		}
		host.SetProgress("색인·보고서 작성");
		StringBuilder coverage = new StringBuilder();
		coverage.Append("LOMExtract 추출 보고서\n");
		coverage.Append("시각 ").Append(started.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
		coverage.Append("게임 ").Append(gameVersion).Append(" / Unity ")
			.Append(Application.unityVersion)
			.Append('\n');
		coverage.Append("언어 ").Append((!string.IsNullOrEmpty(leanLang)) ? leanLang : "(모름)").Append('\n');
		coverage.Append("Lean 방식 ").Append((leanMethod.Length != 0) ? leanMethod : "실패").Append('\n');
		coverage.Append('\n');
		for (int num4 = 0; num4 < log.Count; num4++)
		{
			coverage.Append(log[num4]).Append('\n');
		}
		if (failures.Count > 0)
		{
			coverage.Append("\n[실패]\n");
			for (int num5 = 0; num5 < failures.Count; num5++)
			{
				coverage.Append("  ").Append(failures[num5]).Append('\n');
			}
		}
		if (GameBridge.Trace.Count > 0)
		{
			coverage.Append("\n[예외 기록]\n");
			for (int num6 = 0; num6 < GameBridge.Trace.Count && num6 < 400; num6++)
			{
				coverage.Append("  ").Append(GameBridge.Trace[num6]).Append('\n');
			}
		}
		Pack.WriteText(Path.Combine(root, "report", "coverage.txt"), coverage.ToString());
		string diff = WriteIndex(root, persona, enums, portraits, texts.Count, leanLang, leanMethod, gameVersion);
		log.Add("[index] " + diff.Replace("\n", " "));
		Pack.WriteText(Path.Combine(root, "report", "failures.txt"), (failures.Count != 0) ? (string.Join("\n", failures.ToArray()) + "\n") : "없음\n");
		Pack.WriteText(text: "{\n  \"format\": 1,\n  \"extractor\": \"0.3.2\",\n  \"generated\": " + Pack.Q(started.ToString("yyyy-MM-dd HH:mm:ss")) + ",\n  \"game\": " + Pack.Q(gameVersion) + ",\n  \"unity\": " + Pack.Q(Application.unityVersion) + ",\n  \"language\": " + Pack.Q(leanLang) + ",\n  \"leanMethod\": " + Pack.Q(leanMethod) + ",\n  \"leanKeys\": " + texts.Count + ",\n  \"personas\": " + (persona?.Records.Count ?? 0) + ",\n  \"portraits\": " + (portraits?.Rows.Count ?? 0) + ",\n  \"enumIds\": " + (enums?.Ids().Count ?? 0) + ",\n  \"worldObjects\": " + (world?.Index.Count ?? 0) + ",\n  \"worldFields\": " + (world?.Fields.Count ?? 0) + ",\n  \"worldTexts\": " + (world?.Texts.Count ?? 0) + "\n}\n", path: Path.Combine(root, "meta.json"));
		int secs = (int)(DateTime.Now - started).TotalSeconds;
		host.FinishExtract(summary: "완료 · " + secs + "초\nLean 문구 " + texts.Count + "건 (" + ((leanMethod.Length != 0) ? leanMethod : "실패") + ")\n페르소나 " + (persona?.Records.Count ?? 0) + "명\n초상화 항목 " + (portraits?.Rows.Count ?? 0) + "개\nenum id " + (enums?.Ids().Count ?? 0) + "개\n월드 개체 " + (world?.Index.Count ?? 0) + " · 필드 " + (world?.Fields.Count ?? 0) + " · 문구 " + (world?.Texts.Count ?? 0) + "\n" + diff, root: root, coverage: coverage.ToString());
	}

	private static void WriteLeanPrefixes(string root, Dictionary<string, string> texts)
	{
		Dictionary<string, int> dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, string> text in texts)
		{
			string key = text.Key;
			if (!string.IsNullOrEmpty(key))
			{
				int num = key.IndexOf('/');
				string key2;
				if (num < 0)
				{
					key2 = "(루트)";
				}
				else
				{
					int num2 = key.IndexOf('/', num + 1);
					key2 = ((num2 >= 0) ? key.Substring(0, num2) : key.Substring(0, num));
				}
				dictionary.TryGetValue(key2, out var value);
				dictionary[key2] = value + 1;
			}
		}
		List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(dictionary);
		list.Sort((KeyValuePair<string, int> a, KeyValuePair<string, int> b) => b.Value.CompareTo(a.Value));
		List<string[]> list2 = new List<string[]>();
		for (int num3 = 0; num3 < list.Count; num3++)
		{
			list2.Add(new string[2]
			{
				list[num3].Key,
				list[num3].Value.ToString()
			});
		}
		Pack.WriteRows(Path.Combine(root, "lean", "prefixes.tsv"), list2, "접두사\t문구수");
	}

	private static void WriteLean(string root, string tag, LeanSource src)
	{
		List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>(src.Texts);
		list.Sort((KeyValuePair<string, string> a, KeyValuePair<string, string> b) => string.CompareOrdinal(a.Key, b.Key));
		Pack.WriteTsv(Path.Combine(root, "lean", "lean_" + tag + ".tsv"), list, "key\t본문");
	}

	// 0.60.8 — 일본어 인메모리 사전 스캔: 일본어 모드 실행 시 복호화된 문구 사전은 모드 쪽 정적 필드(혹은 그 인스턴스)에 머문다.
	//          게임 언어 테이블에는 안 보이므로, 프레임워크를 뺀 전 어셈블리의 정적 필드(+그 인스턴스 1-hop)를 훑어
	//          항목 3만 개 이상·표본의 30% 이상이 가나(IDictionary)를 찾아 가장 큰 것을 lean_Japanese로 내린다(읽기 전용 — 원본은 건드리지 않는다).
	//          실패하면 후보 사전(≥5천) 로그를 남겨 다음 대응의 단서로 쓴다.
	private static void ScanJapaneseVault(string root, List<string> log)
	{
		IDictionary best = null;
		string bestDesc = null;
		int bestSize = 0;
		List<string> cands = new List<string>();
		try
		{
			Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
			for (int a = 0; a < asms.Length; a++)
			{
				string asmName = asms[a].GetName().Name ?? string.Empty;
				// 0.60.9 — 크래시 교훈: Unity/프레임워크 어셈블리의 정적 필드 반사 읽기가 프로세스를 죽였다
				//          (스택: ScanJapaneseVault → MonoField.GetValue → mono_field_get_value_object 네이티브 폴트).
				//          → 게임·모드 관리 어셈블리만 훑는다. UnityEngine/System/Mono 계열은 절대 건드리지 않는다.
				bool keep = asmName.StartsWith("LOM", StringComparison.OrdinalIgnoreCase)
					|| asmName.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
					|| asmName.StartsWith("Coffee", StringComparison.OrdinalIgnoreCase)
					|| asmName.StartsWith("CoffeeAssistant", StringComparison.OrdinalIgnoreCase);
				if (!keep)
				{
					continue;
				}
				Type[] types;
				try
				{
					types = asms[a].GetTypes();
				}
				catch (ReflectionTypeLoadException rtle)
				{
					List<Type> ok = new List<Type>();
					for (int q = 0; q < rtle.Types.Length; q++)
					{
						if (rtle.Types[q] != null)
						{
							ok.Add(rtle.Types[q]);
						}
					}
					types = ok.ToArray();
				}
				catch
				{
					continue;
				}
				for (int t2 = 0; t2 < types.Length; t2++)
				{
					// 0.60.9 — Unity 오브젝트/타입은 정적 읽기 자체가 위험 — 후보에서 완전 제외
					if (typeof(UnityEngine.Object).IsAssignableFrom(types[t2]))
					{
						continue;
					}
					FieldInfo[] statics;
					try
					{
						statics = types[t2].GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
					}
					catch
					{
						continue;
					}
					for (int f2 = 0; f2 < statics.Length; f2++)
					{
						if (!DictLike(statics[f2].FieldType)) // 0.60.9 — 사전일 리 없는 필드는 읽지도 않는다
						{
							continue;
						}
						object sv;
						try
						{
							sv = statics[f2].GetValue(null);
						}
						catch
						{
							continue;
						}
						if (sv == null)
						{
							continue;
						}
						string desc = asmName + "." + types[t2].Name + "." + statics[f2].Name;
						Consider(sv, desc, ref best, ref bestDesc, ref bestSize, cands);
						Type svType = sv.GetType();
						if (svType.IsValueType || sv is string || typeof(UnityEngine.Object).IsAssignableFrom(svType))
						{
							continue;
						}
						FieldInfo[] ins;
						try
						{
							ins = svType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
						}
						catch
						{
							continue;
						}
						for (int g = 0; g < ins.Length; g++)
						{
							if (!DictLike(ins[g].FieldType)) // 0.60.9 — 사전 후보 필드만
							{
								continue;
							}
							object v;
							try
							{
								v = ins[g].GetValue(sv);
							}
							catch
							{
								continue;
							}
							if (v == null || ReferenceEquals(v, sv))
							{
								continue;
							}
							Consider(v, desc + "." + ins[g].Name, ref best, ref bestDesc, ref bestSize, cands);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			log.Add("[lean-ja] 스캔 오류 " + ex.Message);
		}
		if (best != null)
		{
			List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
			int withKana = 0;
			foreach (DictionaryEntry de in best)
			{
				string k = de.Key as string;
				string v = de.Value as string;
				if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(v))
				{
					continue;
				}
				rows.Add(new KeyValuePair<string, string>(k, v));
				if (HasKanaText(v))
				{
					withKana++;
				}
			}
			rows.Sort(delegate(KeyValuePair<string, string> x, KeyValuePair<string, string> y)
			{
				return string.CompareOrdinal(x.Key, y.Key);
			});
			Pack.WriteTsv(Path.Combine(root, "lean", "lean_Japanese.tsv"), rows, "key\t본문");
			log.Add("[lean-ja] 발견 " + bestDesc + " · " + rows.Count + "건 · 가나 " + withKana + "건 → lean_Japanese");
		}
		else
		{
			log.Add("[lean-ja] 일본어 표 미발견 — 큰 사전 후보 " + cands.Count + "건");
			for (int c = 0; c < cands.Count && c < 12; c++)
			{
				log.Add("[lean-ja 후보] " + cands[c]);
			}
		}
	}

	private static void Consider(object v, string desc, ref IDictionary best, ref string bestDesc, ref int bestSize, List<string> cands)
	{
		IDictionary d = v as IDictionary;
		if (d == null)
		{
			return;
		}
		int n;
		try
		{
			n = d.Count;
		}
		catch
		{
			return;
		}
		if (n < 5000)
		{
			return;
		}
		int sample = 0;
		int kanaRows = 0;
		try
		{
			foreach (DictionaryEntry de in d)
			{
				string s = de.Value as string;
				if (s != null)
				{
					sample++;
					if (HasKanaText(s))
					{
						kanaRows++;
					}
				}
				if (sample >= 3000)
				{
					break;
				}
			}
		}
		catch
		{
			return;
		}
		if (sample == 0)
		{
			return;
		}
		if (n >= 30000 && kanaRows * 10 >= sample * 3)
		{
			if (n > bestSize)
			{
				best = d;
				bestDesc = desc;
				bestSize = n;
			}
			return;
		}
		if (kanaRows > 0 && cands.Count < 40)
		{
			cands.Add(desc + " (" + n + "건, 가나 " + kanaRows * 100 / sample + "%)");
		}
	}

	// 가나(히라가나·가타카나) 코드포인트 판정 — 리터럴 금지 관례
	private static bool HasKanaText(string s)
	{
		for (int i = 0; i < s.Length; i++)
		{
			int c = s[i];
			if (c >= 0x3041 && c <= 0x30FF)
			{
				return true;
			}
		}
		return false;
	}

	// 0.60.9 — 「사전을 담고 있을 법한 필드 타입」만 고른다 — 읽기 자체를 줄여 크래시 위험과 오버헤드를 함께 줄인다.
	private static bool DictLike(Type ft)
	{
		if (ft == null || ft.IsValueType)
		{
			return false;
		}
		if (typeof(IDictionary).IsAssignableFrom(ft))
		{
			return true;
		}
		if (ft == typeof(object))
		{
			return true;
		}
		return ft.Name.IndexOf("Dictionary", StringComparison.Ordinal) >= 0;
	}

	private static string WriteIndex(string root, PersonaSource persona, EnumSource enums, PortraitSource portraits, int leanKeys, string lang, string method, string gameVersion)
	{
		List<PersonaRecord> list = ((persona != null) ? persona.Records : new List<PersonaRecord>());
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
		string path = Pack.FixPath(Path.Combine(root, "index.tsv"));
		try
		{
			if (File.Exists(path))
			{
				string[] array = File.ReadAllLines(path);
				for (int i = 0; i < array.Length; i++)
				{
					if (!array[i].StartsWith("#"))
					{
						string[] array2 = array[i].Split('\t');
						if (array2.Length >= 2 && array2[0].Length > 0)
						{
							dictionary[array2[0]] = array2[array2.Length - 1];
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("이전 index 읽기", ex);
		}
		StringBuilder stringBuilder = new StringBuilder();
		if (Pack.Ext != ".tsv")
		{
			stringBuilder.Append("# id\t이름\t인물지 문단\t초상화\t해시\n");
		}
		StringBuilder stringBuilder2 = new StringBuilder();
		stringBuilder2.Append("{\n");
		stringBuilder2.Append("  \"format\": 1,\n");
		stringBuilder2.Append("  \"game\": ").Append(Pack.Q(gameVersion)).Append(",\n");
		stringBuilder2.Append("  \"language\": ").Append(Pack.Q(lang)).Append(",\n");
		stringBuilder2.Append("  \"leanMethod\": ").Append(Pack.Q(method)).Append(",\n");
		stringBuilder2.Append("  \"leanKeys\": ").Append(leanKeys).Append(",\n");
		stringBuilder2.Append("  \"items\": [\n");
		int num = 0;
		int num2 = 0;
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		int num3 = 0;
		for (int j = 0; j < list.Count; j++)
		{
			PersonaRecord personaRecord = list[j];
			if (personaRecord.HasData())
			{
				hashSet.Add(personaRecord.Id);
				string text = Pack.Hash(personaRecord.Name + "|" + personaRecord.Title + "|" + string.Join("\n", personaRecord.Intro.ToArray()) + "|" + personaRecord.Portraits.Count);
				stringBuilder.Append(personaRecord.Id).Append('\t').Append(personaRecord.Name)
					.Append('\t')
					.Append(personaRecord.Intro.Count)
					.Append('\t')
					.Append(personaRecord.Portraits.Count)
					.Append('\t')
					.Append(text)
					.Append('\n');
				if (num3 > 0)
				{
					stringBuilder2.Append(",\n");
				}
				stringBuilder2.Append("    {\"id\": ").Append(Pack.Q(personaRecord.Id)).Append(", \"name\": ")
					.Append(Pack.Q(personaRecord.Name))
					.Append(", \"enum\": ")
					.Append(Pack.Q(personaRecord.Enum))
					.Append(", \"intro\": ")
					.Append(personaRecord.Intro.Count)
					.Append(", \"portraits\": ")
					.Append(personaRecord.Portraits.Count)
					.Append(", \"hash\": ")
					.Append(Pack.Q(text))
					.Append("}");
				num3++;
				if (!dictionary.TryGetValue(personaRecord.Id, out var value))
				{
					num++;
				}
				else if (value != text)
				{
					num2++;
				}
			}
		}
		stringBuilder2.Append("\n  ]\n}\n");
		int num4 = 0;
		foreach (KeyValuePair<string, string> item in dictionary)
		{
			if (!hashSet.Contains(item.Key))
			{
				num4++;
			}
		}
		Pack.WriteText(path, stringBuilder.ToString());
		Pack.WriteText(Path.Combine(root, "index.json"), stringBuilder2.ToString());
		StringBuilder stringBuilder3 = new StringBuilder();
		stringBuilder3.Append("신규 ").Append(num).Append(" · 변경 ")
			.Append(num2)
			.Append(" · 삭제 ")
			.Append(num4);
		if (dictionary.Count == 0)
		{
			stringBuilder3.Append(" (첫 추출)");
		}
		Pack.WriteText(Path.Combine(root, "report", "diff.txt"), stringBuilder3.ToString() + "\n추출 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · 인물 " + hashSet.Count + "명\n");
		return stringBuilder3.ToString();
	}
}
