using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

// 인명사전 — 위키가 아니라 **게임 내부 추출물에서만** 만든다 (사용자 지시 2026-12-21).
//   · pack\lean\lean_{Korean,ChineseSimplified,ChineseTraditional,Japanese}.txt 의 Character/<id> (언어별 이름)
//   · pack\enums\characters.tsv (enum 중국어 이름)
//   · pack\index.txt / persona/*.json 의 한국어 이름은 PackLoader가 이미 People에 채운다.
//   표시명 적용은 RealNameById(ChatPlugin)가 담당하고, 이 사전은 언어별 이름 조회·부팅 요약용이다.
//   대명사·배역 표시명인데 대사에서 자기 이름을 밝힌 인물은 RealNameById에 근거 줄과 함께 하드코딩한다.
internal static class NameBook
{
	private static readonly Dictionary<string, Dictionary<string, string>> ById =
		new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

	private static string _loadedRoot;

	// 대명사·배역 표시명인데 **대사에서 자기 이름을 밝힌** 인물(RealNameById와 같은 근거).
	//   한국어 이름은 RealNameById, 다른 언어 이름은 같은 대본 키의 각 언어 대사에서 추출했다
	//   (예: 방진천 D_4_5_3_Break_164 — zh/tw 方震天, ja 方震天). lean Character/<id>는 배역명이라
	//   이 표가 우선한다. oldbeggar1(나리)은 전 언어 대사에서 개인명이 없어 한국어만 둔다.
	private static readonly Dictionary<string, Dictionary<string, string>> RealNames =
		new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
		{
			{ "artist2", L("황금룡", "黃金龍", "黃金龍", "黄金龍") },
			{ "trainee111", L("주오화", "朱五花", "朱五花", "朱五花") }, // 본명 주오화(朱五花): «성은 주(朱)이고…»(D_6_2_1_063). 별명은 화일학(花一鶴)
			{ "trainee101", L("남궁을", "南宫乙", "南宮乙", "南宮乙") },
			{ "trainee102", L("남궁정", "南宫丁", "南宮丁", "南宮丁") },
			{ "trainee103", L("남궁병", "南宫丙", "南宮丙", "南宮丙") },
			{ "trainee311", L("엽고진", "叶鸪辰", "葉鴣辰", "葉鴣辰") },
			{ "trainee363", L("진굴", "陈倔", "陳倔", "陳倔") },
			{ "hero1", L("방진천", "方震天", "方震天", "方震天") },
			{ "hero2", L("제임", "齐壬", "齊壬", "齐壬") },
			{ "blacksmith1", L("단순청", "段纯青", "段純青", "段純青") },
			{ "blacksmith3", L("내신자", "来新子", "來新子", "來新子") },
			// 늙은 거지 1·2는 초상 공유지만 다른 사람: 1 = 청사노괴(사모) = 번소천의 아숙(아재비).
			//   아구(阿狗)는 아숙이 번소천을 부르는 말(작은 강아지 뜻) — 이름이 아니다.
			{ "oldbeggar1", L("청사노괴", "青蛇老怪", "青蛇老怪", "青蛇老怪") },
			// 조활과 친한 대의분타의 거지 = 화이(花二爺)(사용자 확정).
			{ "beggar1", L("화이", "花二爷", "花二爺", "花二爺") },
			// 당록 대본(사용자 확정) — 당문 제자 실명.
			{ "trainee_girl1", L("당민화", "唐敏华", "唐敏華", "唐敏華") },
			{ "trainee_girl8", L("당수수", "唐秀秀", "唐秀秀", "唐秀秀") },
			{ "trainee_girl6", L("당선아", "唐仙儿", "唐仙兒", "唐仙兒") },
			{ "trainee010", L("당우", "唐牛", "唐牛", "唐牛") },
			{ "trainee011", L("당익", "唐翊", "唐翊", "唐翊") },
			{ "trainee012", L("당호", "唐皓", "唐皓", "唐皓") },
			{ "trainee1", L("당천", "唐泉", "唐泉", "唐泉") },
			// 아줌마 2 = 당소루: «바로 나다! 너희들의 대사고 당소루!»(D_S0106_01_011).
			{ "aunt2", L("당소루", "唐小楼", "唐小樓", "唐小樓") },
			// 청성파 장로·제자 도호(자기 소개 대사 근거).
			{ "special410", L("각혜", "觉慧", "覺慧", "覚慧") }, // 숭산파 방장 — «각혜 방장»(T_6_5_3_012·D_6_5_3_080), «覚慧方丈»
			{ "daoshi311", L("회소", "怀素", "懷素", "懷素") },
			{ "trainee314", L("청허자", "清虚子", "清虛子", "清虛子") },
			{ "trainee315", L("벽파자", "碧波子", "碧波子", "碧波子") },
			{ "trainee304", L("서광휘", "徐光辉", "徐光輝", "徐光輝") },
			{ "trainee302", L("성홍년", "盛鸿年", "盛鴻年", "盛鴻年") },
			{ "trainee431", L("공작", "孔雀", "孔雀", "孔雀") },
			{ "trainee491", L("요 씨", "姚", "姚", "姚") },
			{ "daoshi312", L("불평", "不平", "不平", "不平") },
			{ "special827", L("강란", "江澜", "江瀾", "江瀾") },
			{ "special828", L("여자영", "余自咏", "余自詠", "余自詠") },
			{ "trainee202", L("하람", "夏岚", "夏嵐", "夏嵐") },
			{ "trainee303", L("노적", "卢笛", "盧笛", "盧笛") },
			{ "trainee361", L("임지항", "林志恒", "林志恆", "林志恆") },
			{ "trainee362", L("원단", "阮蛋", "阮蛋", "阮蛋") },
			{ "trainee371", L("미구관", "米欧宽", "米歐寬", "米歐寬") },
			{ "stranger1", L("왕눈이", "大眼锥", "大眼錐", "大眼錐") },
			{ "women4", L("손목란", "花木兰", "花木蘭", "花木蘭") },
			// 본명 단지수(special834) = 남궁수(special833, 별칭): 남궁가문 사람인 척 잠깐 «남궁수»라 칭함
			//   (D_3_1_2_3_Break_01_006). 대사수는 단지수가 압도적 — 표시명은 본명 단지수(段智秀)로 통일.
			{ "special834", L("단지수", "段智秀", "段智秀", "段智秀") },
			{ "special833", L("단지수", "南宫秀", "南宮秀", "南宮秀") },
			// 남궁가 하인 104 = 남궁기(special835): 하인 행세로 나오는 배역이 본인(사용자 확정).
			{ "trainee104", L("남궁기", "南宫已", "南宮已", "南宮已") },
			// 당쟁(brother2)이 풀네임을 직접 부르는 대사(D_2_4_10_2_2_018/020/022/024, ch2_4_10_2_2)
			//   같은 키의 zh-cn/zh-tw 대사에서 한자 확인(일본어는 번체와 같은 글자).
			{ "trainee345", L("정간", "丁侃", "丁侃", "丁侃") },
			{ "trainee345_1", L("정간", "丁侃", "丁侃", "丁侃") },
			{ "trainee323", L("뇌유정", "赖裕廷", "賴裕廷", "賴裕廷") },
			{ "trainee323_1", L("뇌유정", "赖裕廷", "賴裕廷", "賴裕廷") },
			{ "trainee335", L("조건군", "曹建军", "曹建軍", "曹建軍") },
			{ "trainee335_1", L("조건군", "曹建军", "曹建軍", "曹建軍") },
			{ "trainee215", L("전승리", "全胜利", "全勝利", "全勝利") },
			{ "trainee215_1", L("전승리", "全胜利", "全勝利", "全勝利") },
			// 남궁노인 = 남궁위: 자기 소개 «나『철편』남궁위일세»(D_5_3_1_063, ch5_3_1).
			{ "elder101", L("남궁위", "南宫伟", "南宮偉", "南宮偉") },
			// 점소이 1 = 3대 천면인마 양현기: 양현기 절명 장면(ch8_2_5_9)에 waiter1 출현,
			//   중국어 «三代人魔楊玄奇»(N_8_2_5_9_003).
			{ "waiter1", L("양현기", "杨玄奇", "楊玄奇", "楊玄奇") },
			// 철권문 노제자 = 적 장로(翟老漢): 자기 소개 «我翟老漢»(D_5_6_8_2_050) 등.
			{ "trainee241", L("적 장로", "翟老汉", "翟老漢", "翟老漢") },
			// 탈백문 제자 225 = 왕오(王老五): 자기 소개 «바로 나, 왕오야!»(D_S2800_03_06_016)·«탈백 왕노오(王老五)»(section_01_free_03_01_041).
			{ "trainee225", L("왕오", "王老五", "王老五", "王老五") },
			{ "ranger4", L("진서", "陈序", "陳序", "陳序") },
		};

	private static Dictionary<string, string> L(string ko, string zhCn, string zhTw, string ja)
	{
		Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
		if (!string.IsNullOrEmpty(ko)) d["ko"] = ko;
		if (!string.IsNullOrEmpty(zhCn)) d["zh_cn"] = zhCn;
		if (!string.IsNullOrEmpty(zhTw)) d["zh_tw"] = zhTw;
		if (!string.IsNullOrEmpty(ja)) d["ja"] = ja;
		return d;
	}

	// 대사 근거 실명(언어별). 없으면 null — 호출 측이 lean/폴백을 쓴다.
	internal static string RealName(string id, string langKey)
	{
		Dictionary<string, string> row;
		string name;
		if (id != null && RealNames.TryGetValue(id, out row) && row.TryGetValue(langKey, out name))
		{
			return name;
		}
		return null;
	}

	// id → 언어 키("ko"/"zh_cn"/"zh_tw"/"ja"/"enum") → 이름
	internal static void Build(string packRoot)
	{
		if (string.IsNullOrEmpty(packRoot) || string.Equals(_loadedRoot, packRoot, StringComparison.Ordinal))
		{
			return;
		}
		ById.Clear();
		_loadRoot(packRoot);
		_loadedRoot = packRoot;
	}

	private static void _loadRoot(string packRoot)
	{
		LoadLean(Path.Combine(Path.Combine(packRoot, "lean"), "lean_Korean.txt"), "ko");
		LoadLean(Path.Combine(Path.Combine(packRoot, "lean"), "lean_ChineseSimplified.txt"), "zh_cn");
		LoadLean(Path.Combine(Path.Combine(packRoot, "lean"), "lean_ChineseTraditional.txt"), "zh_tw");
		LoadLean(Path.Combine(Path.Combine(packRoot, "lean"), "lean_Japanese.txt"), "ja");
		string tsv = Path.Combine(Path.Combine(packRoot, "enums"), "characters.tsv");
		if (!File.Exists(tsv))
		{
			tsv = Path.Combine(Path.Combine(packRoot, "enums"), "characters.txt");
		}
		try
		{
			if (File.Exists(tsv))
			{
				foreach (string line in File.ReadAllLines(tsv, Encoding.UTF8))
				{
					if (line.Length == 0 || line[0] == '#')
					{
						continue;
					}
					string[] parts = line.Split('\t');
					if (parts.Length >= 3 && parts[1].Length > 0 && parts[2].Length > 0)
					{
						Put(parts[1], "enum", parts[2]);
					}
				}
			}
		}
		catch
		{
		}
	}

	private static void LoadLean(string path, string langKey)
	{
		try
		{
			if (!File.Exists(path))
			{
				return;
			}
			using StreamReader reader = new StreamReader(path, Encoding.UTF8);
			string line;
			while ((line = reader.ReadLine()) != null)
			{
				if (line.Length == 0 || line[0] == '#' || !line.StartsWith("Character/", StringComparison.Ordinal))
				{
					continue;
				}
				int tab = line.IndexOf('\t');
				if (tab <= 10)
				{
					continue;
				}
				string id = line.Substring(10, tab - 10);
				string name = line.Substring(tab + 1).Trim();
				if (id.Length > 0 && name.Length > 0)
				{
					Put(id, langKey, name);
				}
			}
		}
		catch
		{
		}
	}

	private static void Put(string id, string langKey, string name)
	{
		Dictionary<string, string> row;
		if (!ById.TryGetValue(id, out row))
		{
			row = new Dictionary<string, string>(StringComparer.Ordinal);
			ById[id] = row;
		}
		if (!row.ContainsKey(langKey))
		{
			row[langKey] = name;
		}
	}

	// 언어별 이름. 없으면 fallback(보통 팩의 한국어 이름).
	internal static string Name(string id, string langKey, string fallback)
	{
		if (string.IsNullOrEmpty(id))
		{
			return fallback;
		}
		Dictionary<string, string> row;
		string name;
		if (ById.TryGetValue(id, out row) && row.TryGetValue(langKey, out name) && name.Length > 0)
		{
			return name;
		}
		return fallback;
	}

	internal static int Count => ById.Count;

	internal static string Summary()
	{
		int ko = 0, zh = 0, tw = 0, ja = 0, en = 0;
		foreach (KeyValuePair<string, Dictionary<string, string>> kv in ById)
		{
			if (kv.Value.ContainsKey("ko")) ko++;
			if (kv.Value.ContainsKey("zh_cn")) zh++;
			if (kv.Value.ContainsKey("zh_tw")) tw++;
			if (kv.Value.ContainsKey("ja")) ja++;
			if (kv.Value.ContainsKey("enum")) en++;
		}
		return "추출 인명사전 " + ById.Count + "명 · 한국어 " + ko + " · 간체 " + zh + " · 정체 " + tw + " · 일본어 " + ja + " · enum " + en;
	}
}
