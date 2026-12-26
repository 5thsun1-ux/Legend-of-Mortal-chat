using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

internal sealed class PackLoader
{
	internal string Root = string.Empty;

	internal bool Available;

	internal readonly List<PersonaCard> People = new List<PersonaCard>();

	// id → 중국어 원 이름(enums/characters.tsv). 초상화 폴더(Special_215_孟珙 등) 매칭에 쓴다.
	internal readonly Dictionary<string, string> CnNames = new Dictionary<string, string>(StringComparer.Ordinal);

	internal readonly List<string> Diag = new List<string>();

	private readonly Dictionary<string, PersonaCard> _byId = new Dictionary<string, PersonaCard>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, List<string[]>> _lineCache = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);

	private List<string[]> _world;

	private Dictionary<string, string> _byCharRaw;

	// 대사 key → 말한 사람(한글 이름). dialogue_by_character.txt는 key를 공유하므로 정확 일치로 찾는다.
	// (커피모드 쪽은 게임 도구가 key를 감춰 포함 매칭을 썼지만 여기서는 키가 있어 더 정확하다)
	private Dictionary<string, string> _speakerByKey;

	// 화자 인물 id 색인(0.53.0 언어 전환 — 표시명을 언어별로 해석하려면 id가 필요). SpeakerOf와 함께 채워진다.
	private Dictionary<string, string> _speakerIdByKey;

	private static readonly object _speakerGate = new object();

	// 제작용 키워드(게임 CharacterTitle·intro 원자료에 섞인 Unity 직렬화 잔재) 판정:
	//   "m_StringValue", "[m_stringvalue]" 같은 값은 별호·인물지로 쓰지 않는다.
	internal static bool IsProdKeyword(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return false;
		}
		string t = s.Trim().Trim('[', ']').Trim();
		return string.Equals(t, "m_stringvalue", StringComparison.OrdinalIgnoreCase) || t.StartsWith("m_", StringComparison.Ordinal);
	}

	// 사용자 지정 별호(게임 원문 intro에 근거한 별명). 값은 언어 인덱스(Lang.Ko=0·ZhCn=1·ZhTw=2·Ja=3) 순서.
	//   한국어(0)는 팩 로드 시 Title을 이 값으로 덮고, 다른 언어는 PromptBuilder가 TextSource보다 우선해 쓴다.
	private static readonly Dictionary<string, string[]> NicknameByLang = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		{ "girl4", new string[] { "금향궁살인마", "金香宫杀人魔", "金香宮殺人魔", "金香宮殺人魔" } },
		{ "brother2", new string[] { "날수상공", "辣手相公", "辣手相公", "悪辣相公" } },
		{ "brother3", new string[] { "유협", "游侠", "遊俠", "遊侠" } },
		{ "brother4", new string[] { "무공불입", "无孔不入", "無孔不入", "無孔不入" } },
		// intro 원문에서 확인한 별호(CharacterTitle이 m_StringValue·없음인 경우). 비협·열골마·광견·창송검객은 CharacterTitle에 있어 자동 적용된다.
		{ "special404", new string[] { "도법장군", "道法将军", "道法將軍", "道法将軍" } },
		{ "special808", new string[] { "풍신", "风神", "風神", "風神" } },
		{ "special205", new string[] { "청화자", "清和子", "清和子", "清和子" } },
		{ "special405", new string[] { "일진도자", "逸尘道子", "逸塵道子", "逸塵道子" } }
	};

	internal static string NicknameFor(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return string.Empty;
		}
		string[] arr;
		if (NicknameByLang.TryGetValue(id, out arr) && Lang.Cur >= 0 && Lang.Cur < arr.Length)
		{
			return arr[Lang.Cur] ?? string.Empty;
		}
		return string.Empty;
	}

	// 현재 언어의 별호·칭호: 사용자 지정 별호가 최우선, 다음은 그 언어의 CharacterTitle,
	//   한국어는 팩 Title. 제작용 키워드(m_StringValue 등)는 비운다.
	internal static string TitleFor(string id, string fallbackTitle)
	{
		string nick = NicknameFor(id);
		if (!string.IsNullOrEmpty(nick))
		{
			return nick;
		}
		if (Lang.Cur != Lang.Ko && !string.IsNullOrEmpty(id))
		{
			string loc = TextSource.Get("CharacterTitle/" + id);
			if (!string.IsNullOrEmpty(loc) && !IsProdKeyword(loc))
			{
				return loc;
			}
		}
		if (Lang.Cur == Lang.Ko && !string.IsNullOrEmpty(fallbackTitle) && !IsProdKeyword(fallbackTitle))
		{
			return fallbackTitle;
		}
		return string.Empty;
	}

	internal string LastWorldReason = string.Empty;

	private List<string[]> _dialogue;

	internal bool WorldLoaded => _world != null && _world.Count > 0;

	internal int WorldRowCount => (_world != null) ? _world.Count : 0;

	internal int DialogueRowCount => (_dialogue != null) ? _dialogue.Count : 0;

	internal bool Locate(string configured)
	{
		List<string> list = new List<string>();
		if (!string.IsNullOrEmpty(configured))
		{
			list.Add(configured);
		}
		try
		{
			string environmentVariable = Environment.GetEnvironmentVariable("LOMCHAT_PACK");
			if (!string.IsNullOrEmpty(environmentVariable))
			{
				list.Add(environmentVariable);
			}
		}
		catch
		{
		}
		try
		{
			list.Add(Path.Combine(BepInEx.Paths.ConfigPath, "LOMChat", "pack"));
		}
		catch
		{
		}
		try
		{
			list.Add(Path.Combine(BepInEx.Paths.ConfigPath, "LOMExtract", "pack"));
		}
		catch
		{
		}
		list.Add(Path.Combine(Directory.GetCurrentDirectory(), "LOMExtract", "pack"));
		for (int i = 0; i < list.Count; i++)
		{
			try
			{
				if (string.IsNullOrEmpty(list[i]))
				{
					continue;
				}
				string text = FindFile(list[i], "index.txt", 3) ?? FindFile(list[i], "index.tsv", 2);
				if (text != null)
				{
					Root = Path.GetDirectoryName(text);
					if (Load())
					{
						return true;
					}
				}
			}
			catch (Exception ex)
			{
				Diag.Add("팩 경로 확인 실패 " + list[i] + ": " + ex.Message);
			}
		}
		Diag.Add("팩(index.txt)을 찾지 못함");
		return false;
	}

	internal static string FindFile(string dir, string name, int depth)
	{
		try
		{
			if (!Directory.Exists(dir))
			{
				return null;
			}
			string text = Path.Combine(dir, name);
			if (File.Exists(text))
			{
				return text;
			}
			if (depth <= 0)
			{
				return null;
			}
			string[] directories = Directory.GetDirectories(dir);
			for (int i = 0; i < directories.Length; i++)
			{
				string text2 = FindFile(directories[i], name, depth - 1);
				if (text2 != null)
				{
					return text2;
				}
			}
		}
		catch
		{
		}
		return null;
	}

	internal bool Load() // 오프라인 테스트에서도 Root만 찍고 호출할 수 있게 (BepInEx 경로 탐색 없음)
	{
		string path = Path.Combine(Root, "index.txt");
		if (!File.Exists(path))
		{
			path = Path.Combine(Root, "index.tsv");
		}
		if (!File.Exists(path))
		{
			Diag.Add("index 파일 없음");
			return false;
		}
		int num = 0;
		try
		{
			using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
			string text;
			while ((text = streamReader.ReadLine()) != null)
			{
				if (text.Length == 0 || text[0] == '#')
				{
					continue;
				}
				string[] array = text.Split('\t');
				if (array.Length >= 2 && array[0].Length != 0)
				{
					PersonaCard personaCard = new PersonaCard();
					personaCard.Id = array[0];
					personaCard.Name = array[1];
					if (array.Length > 2 && int.TryParse(array[2], out var _))
					{
						personaCard.Intro.Add(string.Empty);
					}
					if (array.Length > 3 && int.TryParse(array[3], out var result2))
					{
						personaCard.PortraitCount = result2;
					}
					People.Add(personaCard);
					_byId[personaCard.Id] = personaCard;
					num++;
				}
			}
		}
		catch (Exception ex)
		{
			Diag.Add("index 읽기 실패: " + ex.Message);
			return false;
		}
		Diag.Add("인물 색인 " + num + "명 · " + Root);
		string tsvPath = Path.Combine(Root, "enums", "characters.tsv");
		if (!File.Exists(tsvPath))
		{
			tsvPath = Path.Combine(Root, "enums", "characters.txt");
		}
		if (File.Exists(tsvPath))
		{
			foreach (string tsvLine in File.ReadAllLines(tsvPath, Encoding.UTF8))
			{
				if (tsvLine.Length == 0 || tsvLine[0] == '#')
				{
					continue;
				}
				string[] parts = tsvLine.Split('\t');
				if (parts.Length >= 3 && parts[1].Length != 0 && !CnNames.ContainsKey(parts[1]))
				{
					CnNames[parts[1]] = parts[2];
				}
			}
		}
		string path2 = Path.Combine(Root, "persona");
		int num2 = 0;
		if (Directory.Exists(path2))
		{
			string[] files = Directory.GetFiles(path2, "*.json");
			for (int i = 0; i < files.Length; i++)
			{
				try
				{
					string s = File.ReadAllText(files[i], Encoding.UTF8);
					object root = Json.Parse(s);
					string text2 = Json.GetStr(root, "id");
					if (string.IsNullOrEmpty(text2))
					{
						text2 = Path.GetFileNameWithoutExtension(files[i]);
					}
					if (!_byId.TryGetValue(text2, out var value))
					{
						value = new PersonaCard();
						value.Id = text2;
						People.Add(value);
						_byId[text2] = value;
					}
					string str = Json.GetStr(root, "name");
					if (!string.IsNullOrEmpty(str))
					{
						value.Name = str;
					}
					string str2 = Json.GetStr(root, "title");
					value.Title = ((!string.IsNullOrEmpty(str2) && !IsProdKeyword(str2)) ? str2 : string.Empty);
					if (NicknameByLang.TryGetValue(text2, out string[] nickArr) && nickArr.Length > Lang.Ko)
					{
						value.Title = nickArr[Lang.Ko]; // 한국어 별호가 게임 원자료 칭호보다 우선한다.
					}
					string str3 = Json.GetStr(root, "enum");
					if (!string.IsNullOrEmpty(str3))
					{
						value.EnumName = str3;
					}
					string strMember = Json.GetStr(root, "member");
					if (!string.IsNullOrEmpty(strMember))
					{
						value.MemberName = strMember;
					}
					value.Intro.Clear();
					if (Json.Get(root, "intro") is List<object> list)
					{
						for (int j = 0; j < list.Count; j++)
						{
							string text3 = list[j] as string;
							if (!string.IsNullOrEmpty(text3) && !IsProdKeyword(text3))
							{
								value.Intro.Add(text3);
							}
						}
					}
					num2++;
				}
				catch (Exception ex2)
				{
					Diag.Add("persona 읽기 실패 " + Path.GetFileName(files[i]) + ": " + ex2.Message);
				}
			}
		}
		Diag.Add("persona 파일 " + num2 + "개");
		People.Sort(delegate(PersonaCard a, PersonaCard b)
		{
			bool flag = !string.IsNullOrEmpty(a.Name);
			bool flag2 = !string.IsNullOrEmpty(b.Name);
			return (flag != flag2) ? ((!flag) ? 1 : (-1)) : string.CompareOrdinal(a.Id, b.Id);
		});
		Available = People.Count > 0;
		return Available;
	}

	internal PersonaCard Find(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}
		if (_byId.TryGetValue(key, out var value))
		{
			return value;
		}
		for (int i = 0; i < People.Count; i++)
		{
			if (string.Equals(People[i].Name, key, StringComparison.Ordinal))
			{
				return People[i];
			}
		}
		return null;
	}

	internal List<string[]> Lines(string id, int max)
	{
		List<string[]> list = LoadLines(id);
		if (list == null)
		{
			return new List<string[]>();
		}
		if (max > 0 && list.Count > max)
		{
			List<string[]> list2 = new List<string[]>();
			int num = Math.Max(1, list.Count / max);
			for (int i = 0; i < list.Count; i += num)
			{
				if (list2.Count >= max)
				{
					break;
				}
				list2.Add(list[i]);
			}
			return list2;
		}
		return list;
	}

	private List<string[]> LoadLines(string id)
	{
		if (_lineCache.TryGetValue(id, out var value))
		{
			return value;
		}
		string path = Path.Combine(Root, Path.Combine("story", "lines"));
		string text = Path.Combine(path, SafeName(id) + ".txt");
		if (!File.Exists(text))
		{
			string text2 = Path.Combine(path, SafeName(id) + ".tsv");
			text = ((!File.Exists(text2)) ? null : text2);
		}
		List<string[]> list = new List<string[]>();
		if (text != null)
		{
			try
			{
				using StreamReader streamReader = new StreamReader(text, Encoding.UTF8);
				string text3;
				while ((text3 = streamReader.ReadLine()) != null)
				{
					if (text3.Length != 0 && text3[0] != '#')
					{
						string[] array = text3.Split('\t');
						if (array.Length >= 2 && array[1].Length > 0)
						{
							list.Add(new string[3]
							{
								array[0],
								Unesc(array[1]),
								(array.Length <= 2) ? string.Empty : array[2]
							});
						}
					}
				}
			}
			catch (Exception ex)
			{
				Diag.Add("lines 읽기 실패 " + id + ": " + ex.Message);
			}
		}
		else
		{
			list = LoadFromBigTable(id);
		}
		// ???(unknown) 태그 대사를 대사 내용으로 화자가 판정되는 것만 각 인물에게 재배분한다.
		HashSet<string> attrKeys;
		if (UnknownAttribution.TryGetValue(id, out attrKeys))
		{
			foreach (string[] row in LoadUnknownLines())
			{
				if (attrKeys.Contains(row[0]))
				{
					list.Add(row);
				}
			}
			list.Sort(delegate(string[] a, string[] b)
			{
				return string.CompareOrdinal(a[0], b[0]);
			});
		}
		_lineCache[id] = list;
		if (_byId.TryGetValue(id, out var value2))
		{
			value2.LineCount = list.Count;
		}
		return list;
	}

	// unknown.txt에서 읽은 대사(키·본문·스크립트). 재추출 시 unknown 태그가 그대로면 다시 적용된다.
	private static List<string[]> _unknownCache;

	private List<string[]> LoadUnknownLines()
	{
		if (_unknownCache != null)
		{
			return _unknownCache;
		}
		_unknownCache = new List<string[]>();
		string path = Path.Combine(Root, Path.Combine("story", "lines", "unknown.txt"));
		if (File.Exists(path))
		{
			try
			{
				using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
				string text;
				while ((text = streamReader.ReadLine()) != null)
				{
					if (text.Length != 0 && text[0] != '#')
					{
						string[] array = text.Split('\t');
						if (array.Length >= 2 && array[1].Length > 0)
						{
							_unknownCache.Add(new string[3] { array[0], Unesc(array[1]), (array.Length <= 2) ? string.Empty : array[2] });
						}
					}
				}
			}
			catch
			{
			}
		}
		return _unknownCache;
	}

	// 화자 판정 근거: S0014 여귀(탈백문 무영조)=girl7(욱죽), ch7_0 본궁=girl1, D_8_6_3_102 «夏灵犀»=special829,
	//   ch5_6_7_2 004·006·008(호리화/하람 중 호리화 키)=trainee202, D_5_6_6_2_017(요부지명)=special216,
	//   D_5_6_4_4_4_067(특수806)=special806.
	private static readonly Dictionary<string, HashSet<string>> UnknownAttribution =
		new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
		{
			{ "girl7", new HashSet<string>(StringComparer.Ordinal) { "D_S0014_01_01_003", "D_S0014_01_05_023", "D_S0014_01_05_026", "D_S0014_01_05_028", "D_S0014_01_05_031", "D_S0014_01_05_033", "D_S0014_01_05_035", "D_S0014_01_05_038", "D_S0014_01_05_040", "D_S0014_01_05_042", "D_S0014_01_05_044", "D_S0014_01_05_046", "D_S0014_01_05_047", "D_S0014_01_05_049", "D_S0014_01_05_051", "D_S0014_01_05_053", "D_S0014_01_05_055", "D_S0014_01_05_057", "D_S0014_01_05_059", "D_S0014_01_05_060", "D_S0014_01_05_063" } },
			{ "girl1", new HashSet<string>(StringComparer.Ordinal) { "D_7_0_1_001", "D_7_0_1_003", "D_7_0_1_004", "D_7_0_1_005", "D_7_0_2_001", "D_7_0_2_002" } },
			{ "special829", new HashSet<string>(StringComparer.Ordinal) { "D_8_6_3_102" } },
			{ "trainee202", new HashSet<string>(StringComparer.Ordinal) { "D_5_6_7_2_004", "D_5_6_7_2_006", "D_5_6_7_2_008" } },
			{ "special216", new HashSet<string>(StringComparer.Ordinal) { "D_5_6_6_2_017" } },
			{ "special806", new HashSet<string>(StringComparer.Ordinal) { "D_5_6_4_4_4_067" } },
		};

	private List<string[]> LoadFromBigTable(string id)
	{
		List<string[]> list = new List<string[]>();
		string path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.txt"));
		if (!File.Exists(path))
		{
			path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.tsv"));
		}
		if (!File.Exists(path))
		{
			return list;
		}
		try
		{
			using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
			string text;
			while ((text = streamReader.ReadLine()) != null)
			{
				if (text.Length == 0 || text[0] == '#')
				{
					continue;
				}
				int num = text.IndexOf('\t');
				if (num > 0 && string.Compare(text, 0, id, 0, num, StringComparison.Ordinal) == 0 && num == id.Length)
				{
					string[] array = text.Split('\t');
					if (array.Length >= 3 && array[2].Length > 0)
					{
						list.Add(new string[3]
						{
							array[1],
							Unesc(array[2]),
							(array.Length <= 3) ? string.Empty : array[3]
						});
					}
					if (list.Count > 4000)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Diag.Add("big table 읽기 실패: " + ex.Message);
		}
		return list;
	}

	// 목록(BuildGroups)을 만들기 전에 모든 인물 카드의 LineCount를 실제 값으로 채운다.
	// Lines()는 게으름(lazy) — 그 인물의 대사를 처음 읽을 때만 LineCount를 채우기 때문에,
	// 이 패스 없이 부팅 직후의 BuildGroups는 모두 0줄로 봐서 «대사 3줄 이하 숨김»에 전 인물을 다 걸러버린다.
	// 인물별 파일은 한 번에 센 뒤(캐시 안 함), 파일 없는 id만 큰 테이블을 단 한 번 훑어 채운다.
	internal void EnsureLineCounts()
	{
		try
		{
			string dir = Path.Combine(Root, Path.Combine("story", "lines"));
			List<string> missing = new List<string>();
			foreach (PersonaCard p in People)
			{
				if (string.IsNullOrEmpty(p.Id))
				{
					continue;
				}
				p.LineCount = 0;
				string text = Path.Combine(dir, SafeName(p.Id) + ".txt");
				if (!File.Exists(text))
				{
					text = Path.Combine(dir, SafeName(p.Id) + ".tsv");
				}
				if (File.Exists(text))
				{
					p.LineCount = CountLineFile(text);
				}
				else
				{
					missing.Add(p.Id);
				}
			}
			if (missing.Count == 0)
			{
				return;
			}
			Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
			string path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.txt"));
			if (!File.Exists(path))
			{
				path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.tsv"));
			}
			if (File.Exists(path))
			{
				using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
				string text2;
				while ((text2 = streamReader.ReadLine()) != null)
				{
					if (text2.Length == 0 || text2[0] == '#')
					{
						continue;
					}
					int num = text2.IndexOf('\t');
					if (num <= 0)
					{
						continue;
					}
					string[] array = text2.Split('\t');
					if (array.Length < 3 || array[2].Length == 0)
					{
						continue;
					}
					string id = text2.Substring(0, num);
					counts.TryGetValue(id, out var c);
					counts[id] = c + 1;
				}
			}
			foreach (string id2 in missing)
			{
				if (counts.TryGetValue(id2, out var c2) && _byId.TryGetValue(id2, out var card))
				{
					card.LineCount = c2;
				}
			}
		}
		catch (Exception ex)
		{
			Diag.Add("LineCount 채우기 실패: " + ex.Message);
		}
	}

	// Lines()와 같은 유효 행 규칙(주석·빈 줄 제외, «키\t대사» 형태)으로 개수만 센다.
	private static int CountLineFile(string path)
	{
		int n = 0;
		try
		{
			using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
			string text;
			while ((text = streamReader.ReadLine()) != null)
			{
				if (text.Length == 0 || text[0] == '#')
				{
					continue;
				}
				string[] array = text.Split('\t');
				if (array.Length >= 2 && array[1].Length > 0)
				{
					n++;
				}
			}
		}
		catch
		{
		}
		return n;
	}

	internal List<string[]> SearchWorld(string query, int max)
	{
		return SearchWorld(query, null, max);
	}

	internal List<string[]> SearchWorld(string name, string id, int max)
	{
		List<string[]> list = SearchRaw(name, max);
		if (list.Count == 0 && !string.IsNullOrEmpty(id) && id != name)
		{
			list = SearchRaw(id, max);
			if (list.Count > 0)
			{
				LastWorldReason = "id(" + id + ") 로 " + list.Count + "건";
			}
		}
		if (list.Count == 0)
		{
			if (_world == null || _world.Count == 0)
			{
				LastWorldReason = "world/text.txt 없음 또는 비어 있음";
			}
			else
			{
				LastWorldReason = "'" + (name ?? string.Empty) + "' 매칭 0건 (world " + _world.Count + "행)";
			}
		}
		return list;
	}

	private List<string[]> SearchRaw(string query, int max)
	{
		List<string[]> list = new List<string[]>();
		if (string.IsNullOrEmpty(query))
		{
			return list;
		}
		if (_world == null)
		{
			_world = new List<string[]>();
			string path = Path.Combine(Root, Path.Combine("world", "text.txt"));
			if (!File.Exists(path))
			{
				path = Path.Combine(Root, Path.Combine("world", "text.tsv"));
			}
			if (File.Exists(path))
			{
				try
				{
					using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
					string text;
					while ((text = streamReader.ReadLine()) != null)
					{
						if (text.Length != 0 && text[0] != '#')
						{
							string[] array = text.Split('\t');
							if (array.Length >= 4)
							{
								_world.Add(array);
							}
						}
					}
				}
				catch (Exception ex)
				{
					Diag.Add("world 읽기 실패: " + ex.Message);
				}
			}
		}
		if (_world == null)
		{
			LastWorldReason = "world/text.txt 없음";
			return list;
		}
		for (int i = 0; i < _world.Count; i++)
		{
			if (list.Count >= max)
			{
				break;
			}
			for (int j = 0; j < 3; j++)
			{
				if (_world[i][j].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					list.Add(_world[i]);
					break;
				}
			}
		}
		return list;
	}

	internal List<string[]> SearchDialogue(string kw, int max)
	{
		List<string[]> list = new List<string[]>();
		if (string.IsNullOrEmpty(kw) || kw.Length < 2)
		{
			return list;
		}
		EnsureDialogue();
		for (int i = 0; i < _dialogue.Count; i++)
		{
			if (list.Count >= max)
			{
				break;
			}
			string text2 = _dialogue[i][1];
			if (text2.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				list.Add(_dialogue[i]);
			}
		}
		return list;
	}

	// 순위형 대사 검색 — SearchDialogue의 «파일 앞에서부터 max개»가 일으킨 누락 방지(2026-11-19 포도 사건):
	// dialogue.txt는 스토리 순이라 "포도" 앞쪽 3건은 초장면 동음.hit("…육포도 있고", 청포도 빙수…)가 다 먹고,
	// 뒤쪽(양양 S2321 포도 협상 등) 현 대화방 인물의 진짜 포도 대사는 아예 못 뽑았다.
	// → 전 후보를 scanned 후 «대화방 인물이 직접 말함(+8) / 앞뒤 2줄 안에 그 인물이 있음(+5)»로 매겨 상위만 돌려준다.
	// primary = 지금 대화방 인물 이름 집합(sceneNames). 동일 점수는 파일 순 유지(결정적).
	internal List<string[]> SearchDialogueRanked(string kw, int max, HashSet<string> primary)
	{
		List<string[]> list = new List<string[]>();
		if (string.IsNullOrEmpty(kw) || kw.Length < 2 || max <= 0)
		{
			return list;
		}
		EnsureDialogueIndex();
		List<int> hits = new List<int>();
		for (int i = 0; i < _dialogue.Count; i++)
		{
			if (_dialogue[i][1].IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				hits.Add(i);
				if (hits.Count >= 400)
				{
					break; // 잡음 단어를 위한 상한 — 이 정도면 어떤 키워드든 수 ms 내
				}
			}
		}
		int[] scores = new int[hits.Count];
		for (int h = 0; h < hits.Count; h++)
		{
			scores[h] = RankHit(hits[h], primary);
		}
		List<int> order = new List<int>();
		for (int h = 0; h < hits.Count; h++)
		{
			order.Add(h);
		}
		order.Sort(delegate(int a, int b)
		{
			int c = scores[b].CompareTo(scores[a]);
			return (c != 0) ? c : hits[a].CompareTo(hits[b]);
		});
		for (int o = 0; o < order.Count && list.Count < max; o++)
		{
			list.Add(_dialogue[hits[order[o]]]);
		}
		return list;
	}

	// 후보 한 줄의 순위 점수 — 현 대화방 인물이 직접 말했으면 최고, 앞뒤 2줄 안에 그 인물이 있으면 차점.
	private int RankHit(int dialogueIndex, HashSet<string> primary)
	{
		if (primary == null || primary.Count == 0)
		{
			return 0;
		}
		string who = SpeakerOf(_dialogue[dialogueIndex][0]);
		if (!string.IsNullOrEmpty(who) && primary.Contains(who))
		{
			return 8;
		}
		List<string[]> ctx = ContextAround(_dialogue[dialogueIndex][0], 2);
		if (ctx != null)
		{
			for (int c = 0; c < ctx.Count; c++)
			{
				string cw = SpeakerOf(ctx[c][0]);
				if (!string.IsNullOrEmpty(cw) && primary.Contains(cw))
				{
					return 5;
				}
			}
		}
		return 0;
	}

	// 대사 블록(키에서 마지막 숫자 구간을 뺀 접두사) 전체 — 한 대화 구간(스크립트 조각)의 모든 대사.
	//   전수 확인(2026-12-21): 76,956키 전원의 마지막 구간은 숫자(줄 번호)다. 블록 기억(들음/말함)용.
	internal List<string[]> BlockRows(string prefix)
	{
		List<string[]> res = new List<string[]>();
		if (string.IsNullOrEmpty(prefix))
		{
			return res;
		}
		EnsureDialogue();
		string head = prefix + "_";
		for (int i = 0; i < _dialogue.Count; i++)
		{
			string key = _dialogue[i][0];
			if (!key.StartsWith(head, StringComparison.Ordinal))
			{
				continue;
			}
			string last = key.Substring(head.Length);
			bool digits = last.Length > 0;
			for (int j = 0; j < last.Length; j++)
			{
				if (last[j] < '0' || last[j] > '9')
				{
					digits = false;
					break;
				}
			}
			if (digits)
			{
				res.Add(_dialogue[i]);
			}
		}
		return res;
	}

	// 대사 키 → 대본 이름 정확 매핑(0.58.3) — dialogue.txt의 3번째 열이 정답이라 접두사 추론보다 먼저 쓴다.
	// 접두사만으론 D_5_5_2_Break_01_049 ↔ ch5_5_2_break_start_01(Break/break_start 불일치)를 못 찾아 회차 필터가 fail-open 됐다.
	private System.Collections.Generic.Dictionary<string, string> _keyScript;

	internal string ScriptForKey(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		if (_keyScript == null)
		{
			EnsureDialogue();
			System.Collections.Generic.Dictionary<string, string> m = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
			for (int i = 0; i < _dialogue.Count; i++)
			{
				string[] r = _dialogue[i];
				if (r.Length >= 3 && !string.IsNullOrEmpty(r[2]) && !m.ContainsKey(r[0]))
				{
					m[r[0]] = r[2];
				}
			}
			_keyScript = m;
		}
		string s;
		return _keyScript.TryGetValue(key, out s) ? s : string.Empty;
	}

	private void EnsureDialogue()
	{
		if (_dialogue != null)
		{
			return;
		}
		_dialogue = new List<string[]>();
		string path = Path.Combine(Root, Path.Combine("story", "dialogue.txt"));
		if (!File.Exists(path))
		{
			path = Path.Combine(Root, Path.Combine("story", "dialogue.tsv"));
		}
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
			string text;
			while ((text = streamReader.ReadLine()) != null)
			{
				if (text.Length != 0 && text[0] != '#')
				{
					string[] array = text.Split('\t');
					if (array.Length >= 2 && array[1].Length >= 4)
					{
						_dialogue.Add(array);
					}
					if (_dialogue.Count > 300000)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Diag.Add("dialogue 읽기 실패: " + ex.Message);
		}
	}

	// key → dialogue.txt 행 번호, key → 그 대본 안에서의 줄번호(1부터), 대본 이름 → 총 줄 수.
	// 조회 결과의 «앞뒤 문장»과 〔장면 n/m〕 라벨을 위한 색인으로, 대화가 한 번 로드될 때 함께 만든다.
	private Dictionary<string, int> _dialoguePos;

	private Dictionary<string, int> _keySeqNo;

	private Dictionary<string, int> _scriptRowCount;

	private void EnsureDialogueIndex()
	{
		if (_dialoguePos != null)
		{
			return;
		}
		EnsureDialogue();
		_dialoguePos = new Dictionary<string, int>(StringComparer.Ordinal);
		_keySeqNo = new Dictionary<string, int>(StringComparer.Ordinal);
		_scriptRowCount = new Dictionary<string, int>(StringComparer.Ordinal);
		for (int i = 0; i < _dialogue.Count; i++)
		{
			string[] row = _dialogue[i];
			if (row.Length == 0 || string.IsNullOrEmpty(row[0]))
			{
				continue;
			}
			if (!_dialoguePos.ContainsKey(row[0]))
			{
				_dialoguePos[row[0]] = i;
				string script = ((row.Length > 2) ? row[2] : string.Empty);
				if (script.Length > 0)
				{
					int n = _scriptRowCount.TryGetValue(script, out int v) ? v : 0;
					n++;
					_scriptRowCount[script] = n;
					_keySeqNo[row[0]] = n;
				}
			}
		}
	}

	// 검색된 대사 키의 «같은 대본 앞뒤 radius개» 인접 대사 — dialogue.txt는 대본(script)별로 스토리 순서가 유지돼 있어
	// 붙어 있는 행이 곧 직전·직후 대사다(한 문장만 따로 보면 문맥을 못 잡는 문제 — 2026-11-19 요구).
	// 시간 순으로 { key, 원문(escaped), 표식 }를 돌려준다. 표식은 «앞» · «해당» · «뒤».
	// 키를 색인에서 못 찾거나 대본 열이 없거나 인접 행이 하나도 없으면 null — 호출 쪽이 한 줄 형식으로 폴백한다.
	internal List<string[]> ContextAround(string key, int radius)
	{
		if (string.IsNullOrEmpty(key) || radius <= 0)
		{
			return null;
		}
		EnsureDialogueIndex();
		int idx;
		if (!_dialoguePos.TryGetValue(key, out idx))
		{
			return null;
		}
		string[] row = _dialogue[idx];
		string script = ((row.Length > 2) ? row[2] : string.Empty);
		if (script.Length == 0)
		{
			return null;
		}
		int a = idx;
		while (a - 1 >= 0 && idx - a < radius && _dialogue[a - 1].Length > 2 && _dialogue[a - 1][2] == script)
		{
			a--;
		}
		int b = idx;
		while (b + 1 < _dialogue.Count && b - idx < radius && _dialogue[b + 1].Length > 2 && _dialogue[b + 1][2] == script)
		{
			b++;
		}
		if (a == idx && b == idx)
		{
			return null; // 앞뒤가 하나도 없으면 기존 한 줄 형식이 그대로 낫다
		}
		List<string[]> res = new List<string[]>();
		for (int k = a; k <= b; k++)
		{
			string[] r = _dialogue[k];
			res.Add(new string[3] { r[0], r[1], (k == idx) ? "해당" : ((k < idx) ? "앞" : "뒤") });
		}
		return res;
	}

	// 〔장면〕 라벨용 — "대본명 · n/m"(이 대사가 그 대본에서 몇 번째 대사인지). 모르면 빈 문자열.
	// 회상 로그(Type==Story)의 Key는 본문이 비어 있어 localize가 필요한 행이다(2026-11-24 실측). dialogue.txt 색인에서 원문(escaped)을 돌려준다.
	// 없으면 빈 문자열 — 호출 쪽이 Unesc 후 언어 테이블(TextSource)과 조합한다.
	internal string DialogueForKey(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		EnsureDialogueIndex();
		int idx;
		if (!_dialoguePos.TryGetValue(key, out idx))
		{
			return string.Empty;
		}
		string[] row = _dialogue[idx];
		return (row.Length > 1) ? row[1] : string.Empty;
	}

	internal string ScriptPosOf(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		EnsureDialogueIndex();
		int idx;
		if (!_dialoguePos.TryGetValue(key, out idx))
		{
			return string.Empty;
		}
		string[] row = _dialogue[idx];
		string script = ((row.Length > 2) ? row[2] : string.Empty);
		if (script.Length == 0)
		{
			return string.Empty;
		}
		int seq = _keySeqNo.TryGetValue(key, out int s) ? s : 0;
		int total = _scriptRowCount.TryGetValue(script, out int t) ? t : 0;
		return script + " · " + seq + "/" + total;
	}

	internal string DiagReport()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("팩: ").Append(Root).Append('\n');
		stringBuilder.Append("인물: ").Append(People.Count).Append("명\n");
		string[] array = new string[5] { "persona", "story", "world", "catalog", "meta.json" };
		for (int i = 0; i < array.Length; i++)
		{
			string path = Path.Combine(Root, array[i]);
			stringBuilder.Append("  ").Append(array[i]).Append(": ");
			if (Directory.Exists(path))
			{
				string[] files = Directory.GetFiles(path);
				stringBuilder.Append("폴더 · 파일 ").Append(files.Length).Append('개');
			}
			else if (File.Exists(path))
			{
				stringBuilder.Append("있음");
			}
			else
			{
				stringBuilder.Append("없음");
			}
			stringBuilder.Append('\n');
		}
		stringBuilder.Append("world 행: ").Append(WorldRowCount).Append('\n');
		stringBuilder.Append("world 검색: ").Append((!string.IsNullOrEmpty(LastWorldReason)) ? LastWorldReason : "(아직 없음)").Append('\n');
		for (int j = 0; j < Diag.Count; j++)
		{
			stringBuilder.Append("· ").Append(Diag[j]).Append('\n');
		}
		return stringBuilder.ToString();
	}

	internal string SpeakerOf(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		Dictionary<string, string> m = _speakerByKey;
		if (m == null)
		{
			m = new Dictionary<string, string>(StringComparer.Ordinal);
			Dictionary<string, string> ids = new Dictionary<string, string>(StringComparer.Ordinal);
			string path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.txt"));
			if (!File.Exists(path))
			{
				path = Path.Combine(Root, Path.Combine("story", "dialogue_by_character.tsv"));
			}
			if (File.Exists(path))
			{
				try
				{
					using StreamReader streamReader = new StreamReader(path, Encoding.UTF8);
					string text;
					while ((text = streamReader.ReadLine()) != null)
					{
						if (text.Length == 0 || text[0] == '#')
						{
							continue;
						}
						int tab = text.IndexOf('\t');
						if (tab <= 0)
						{
							continue;
						}
						string idv = text.Substring(0, tab);
						string[] array = text.Split('\t');
						if (array.Length < 2 || array[1].Length == 0)
						{
							continue;
						}
						if (idv == "narrative")
						{
							m[array[1]] = "나레이션";
							ids[array[1]] = "narrative";
							continue;
						}
						m[array[1]] = (_byId.TryGetValue(idv, out var card) && !string.IsNullOrEmpty(card.Name)) ? card.Name : idv;
						ids[array[1]] = idv;
					}
				}
				catch (Exception ex)
				{
					Diag.Add("speaker 색인 읽기 실패: " + ex.Message);
				}
			}
			_speakerByKey = m;
			lock (_speakerGate)
			{
				_speakerIdByKey = ids;
			}
		}
		string value;
		return m.TryGetValue(key, out value) ? value : string.Empty;
	}

	// 0.53.0(언어 전환) — 화자의 인물 id(dialogue_by_character 첫 칸). 표시명은 언어별로 Character/<id>에서 해석한다(QueryFormat).
	internal string SpeakerIdOf(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		SpeakerOf(key); // 색인이 아직이면 이 호출이 채운다(두 사전은 함께 만들어진다).
		Dictionary<string, string> m = _speakerIdByKey;
		if (m == null)
		{
			return string.Empty;
		}
		string idv;
		return m.TryGetValue(key, out idv) ? idv : string.Empty;
	}

	// 0.57.6(«게임 안의 최근 대화») — 그 대본에서 화자가 idA·idB인 행만 대본 순서대로: { 키, 원문(escaped), 화자 id }.
	// dialogue.txt는 대본별로 스토리 순서가 유지된다(ContextAround와 같은 가정). dialogue_by_character에 없는 행(나레이션 등)은 빠진다.
	internal List<string[]> ScriptExchange(string script, string idA, string idB)
	{
		List<string[]> res = new List<string[]>();
		if (string.IsNullOrEmpty(script) || (string.IsNullOrEmpty(idA) && string.IsNullOrEmpty(idB)))
		{
			return res;
		}
		EnsureDialogueIndex();
		for (int i = 0; i < _dialogue.Count; i++)
		{
			string[] r = _dialogue[i];
			if (r.Length < 3 || r[2] != script)
			{
				continue;
			}
			string sid = SpeakerIdOf(r[0]);
			if (sid.Length > 0 && (sid == idA || sid == idB))
			{
				res.Add(new string[3] { r[0], r[1], sid });
			}
		}
		return res;
	}

	// 대본 이름이 대사 색인에 있는지 — 세이브 기록 키 접두사 → 대본 매핑용(0.57.6).
	internal bool HasScript(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return false;
		}
		EnsureDialogueIndex();
		return _scriptRowCount.ContainsKey(s);
	}

	internal List<string[]> LinesMany(List<string> ids, int max)
	{
		List<string[]> merged = new List<string[]>();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		foreach (string id in ids)
		{
			List<string[]> part = Lines(id, max);
			for (int i = 0; i < part.Count && merged.Count < max; i++)
			{
				if (seen.Add(part[i][part[i].Length - 1]))
				{
					merged.Add(part[i]);
				}
			}
		}
		return merged;
	}

	internal static string Unesc(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return s;
		}
		if (s.IndexOf('\\') < 0)
		{
			return s;
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length);
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c != '\\' || i + 1 >= s.Length)
			{
				stringBuilder.Append(c);
				continue;
			}
			switch (s[i + 1])
			{
			case 't':
				stringBuilder.Append('\t');
				i++;
				break;
			case 'n':
				stringBuilder.Append('\n');
				i++;
				break;
			case 'r':
				stringBuilder.Append('\r');
				i++;
				break;
			case '\\':
				stringBuilder.Append('\\');
				i++;
				break;
			default:
				stringBuilder.Append(c);
				break;
			}
		}
		return stringBuilder.ToString();
	}

	internal static string SafeName(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return "_";
		}
		StringBuilder stringBuilder = new StringBuilder(id.Length);
		foreach (char c in id)
		{
			bool flag = c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || c < ' ';
			stringBuilder.Append((!flag) ? c : '_');
		}
		return stringBuilder.ToString();
	}
}
