using System;
using System.Collections.Generic;

namespace LOMChat;

// [관계와 수치] — 대화 직전 «인물이 조활에게 느끼는 호감도»와 «심상(心相)»을 프롬프트에 넣어 준다(0.52.0 사용자 요구).
// 원시 값은 GameProgress가 리플렉션으로 읽는다:
//   · 인물 호감도 = Mortal.Core.PlayerStatManagerData.Relationships.Get(RelationshipStatType.<멤버>).Value (0~100)
//     멤버 이름(한자)은 persona json의 "member"와 동일 — 小師妹 ↔ sister1 등 1:1로 대응한다.
//   · 심상       = Stats.Get(GameStatType 6=心理衛生).Value — 게임 내 용어 «심상»(System/Header/Mental, 기능 설명문 실측).
//   · 문파 호감도 = MissionManagerData.FlagsCollection의 H 플래그(State) — 이름은 게임 언어 테이블 Flag/Name과 같다.
// 여기서는 그 값들로 시스템 프롬프트 줄을 조립하는 순수 포맷 계층만 둔다(게임 형식 참조 없음 → 하네스로 오프라인 검증).
internal static class RelationText
{
	// 문파 호감도 플래그 — 세이브·게임 테이블에서 실측한 코드(커피모드 수치 패널과 같은 값).
	internal static readonly string[][] FactionFlags = new string[12][]
	{
		new string[2] { "H00001", "청성파" },
		new string[2] { "H00002", "전진교" },
		new string[2] { "H00003", "아미파" },
		new string[2] { "H00004", "공동파" },
		new string[2] { "H00005", "숭산파" },
		new string[2] { "H00006", "점창파" },
		new string[2] { "H01001", "남궁세가" },
		new string[2] { "H01002", "금향궁" },
		new string[2] { "H01003", "상관세가" },
		new string[2] { "H02001", "개방" },
		new string[2] { "H02002", "비석방" },
		new string[2] { "H02003", "니교" }
	};

	// 마음에 둔 사람(心上人) 인덱스 → 인물 id — 게임 자체 문자열 Story/M_Lover_00~08 «心上人已变为X» 대응표(2026-11-19 실측):
	//   0=唐默鈴(sister1 본명) 1=瑞杏(girl1) 2=葉雲裳(girl2) 3=虞小梅(girl5) 4=上官螢(girl9) 5=夏侯蘭(girl6) 6=郁竹(girl7) 7=魏菊(girl8) 8=龍湘(girl4).
	// 값은 GameProgress.ReadLover(GameStatType 25=愛人)가 읽는다. 이름 표기는 각 언어의 Character/<id>를 쓴다(TextSource).
	internal static readonly string[] LoverIds = new string[9] { "sister1", "girl1", "girl2", "girl5", "girl9", "girl6", "girl7", "girl8", "girl4" };

	// ── 호감도 판정 세 종류 + 집단별 층위판(0.54.5 — 시나리오 조건 710개·게이트 연결 이벤트 텍스트 실측) ──
	// 전 인물 사다리 측정표(ladder_scale.md, 2026-11-20): 가족 게이트 {15~50}·연인 상단 65(郁竹 부부의 정)/75(小師妹)/80(夏侯蘭)·강호 최고 45(瑞笙 공개 옹호) — 아래 경계값 전부 실측과 일치 확인.
	// (A) 당문 식구(순수 가족) — 大師兄(brother1)·二师兄(brother2)·三师兄(brother3)·四师兄(brother4)·掌門人(master).
	//     · 태생부터 동거하는 사제·남매라 만남 게이트 없음(항상 Active). 호감도는 «정도의 온기» 0~100 전체 눈금.
	//     · 가족 층위(FamilyTier): <15 서먹 경계 · 15~29 정 오름 · 30~39 서로 챙김 · 40~49 목숨을托付하는 사이 · 50+ 피보다 진한 식구.
	//       대사 앵커: 35 Ch_2_2_3_4_1_1_002 «사형 안색만 보고 먼저 나선다» · 43 Ch_0_M_03_02_002 목숨보다 아꼈던 포도주 유산 · 50 S0501_01_003 떠나며 나누는 회한.
	//     ※ 소사매(小師妹 sister1, 본명 唐默鈴)는 당문에서 자랐지만 (B) 연인 후보에 속한다 — 관계가 «동생 → 연인»으로 바뀔 수 있으므로 B 규칙으로 처리.
	// (B) 연인 후보(히로인) 9인 — sister1 小師妹/唐默鈴·girl1 瑞杏·girl2 葉雲裳·girl4 龍湘·girl5 虞小梅·girl6 夏侯蘭·girl7 郁竹·girl8 魏菊·girl9 上官螢.
	//     · 호감도 0~100 전체 눈금 + «心上人» 깃발(GameStatType 25=愛人, 값 0~8=LoverIds 인덱스)이 겹침 — 한 명만 연인으로 지정.
	//     · 연애 층위(LoverTier): <10 아직 남남 · 10~19 눈 여김 · 20~29 설렘 · 30~39 정 자람 · 40~49 연모 확인 · 50~64 목숨 같은 사랑 · 65+ 부부 뺨치는 정.
	//       대사 앵커: 20 Ch_2_2_3_4_3_Break… 네 칭찬 전해 듣고 흐뭇 · 30 Ch_2_2_6_5_004 소사매에게 간식 싸다 줌 · 40 Ch_2_2_6_4_003·Talk_Girl_05_11 · 60 Ch_5_4_8_9_002 어둠에서 눈물 훔치며 업음 · 65 Ch_5_6_4_4_4_004 «이불 아래 부부의 정».
	//     · Romance 분기는 «心上人=X 且 好感度_X ≥ N» 결합(小師妹 ≥50/65·郁竹 ≥45·葉雲裳 ≥40·上官螢 ≥40·龍湘 ≥30). 실측 요구 최고 夏侯蘭 80. girl1 瑞杏은 호감 게이트 없이 기치 진행(그래도 후보).
	//     · 연인 여부는 관계 줄과 별줄(rel.lover) — 고백 전이면 안 뜸. 후보 여러 명이 동시에 높아도 실제 연인은 «心上人» 한 명뿐.
	// (A)(B)는 «100까지 나오는» 집단이며 각자 층위 이름을 관계 줄에 덧붙인다(rel.fam0~4 · rel.rom0~6).
	// (C) 그 밖의 강호 인물 — 같은 0~100 필드지만 이벤트가 터지는 값이 낮다(710개 집계 실증):
	//     · 호감 ≥50 분기는 예외 없이 (A)(B)에게만. 그 밖은 최고 45(南宮淺)·대부분 ≤30, 임계값이 아래 사다리에 군집.
	//     · 값이 낮어도 정이 얕은 게 아니므로 관계 줄에 단계를 못 박는다(AI가 «호감 12 = 아직 남남»으로 오독 방지):
	//       0=모르는 사람 · 5=얼굴만 아는 사이 · 10=알고 지내는 친구 · 20=친한 친구 · 30=가장 친한 친구 · 40=생사지교(TierIndex가 ≥40 흡수).
	// 판정은 id 우선, id가 없으면 한자 멤버명(열거 이름)으로 판단.
	// ※ 0.54.4까지의 결함: 호출 측이 p[1]에 id 대신 표시 이름을 넣어 한자만 봤고, 그마저 집합은 id라 항상 false → 전원 강호 단계판으로 나가던 것을 0.54.5에서 교정.
	private static readonly HashSet<string> FamilyIds = new HashSet<string>(StringComparer.Ordinal)
	{
		"brother1", "brother2", "brother3", "brother4", "master"
	};

	private static readonly HashSet<string> FamilyMembersCn = new HashSet<string>(StringComparer.Ordinal)
	{
		"大師兄", "二師兄", "三師兄", "四師兄", "掌門人"
	};

	// 연인 후보 9인 — girl2_*/girl5_*는 인물 상태 변종이라 같은 눈금. sister1은 당문이도 겸하나 후보 소속(小師妹→恋人 전환 가능).
	private static readonly HashSet<string> HeroineIds = new HashSet<string>(StringComparer.Ordinal)
	{
		"sister1", "girl1", "girl2", "girl4", "girl5", "girl6", "girl7", "girl8", "girl9"
	};

	private static readonly HashSet<string> HeroineMembersCn = new HashSet<string>(StringComparer.Ordinal)
	{
		"小師妹", "瑞杏", "葉雲裳", "龍湘", "虞小梅", "夏侯蘭", "郁竹", "魏菊", "上官螢"
	};

	// 조건 정의(커피모드 conditions.json)의 «好感度_이름» 표기 → 인물 id 대조표(0.54.8, FavorLines용).
	// 런타임 실측 34종 전수 확인(cond/runtime_member_names.txt): 조건부는 간체 표기를 쓴다(大师兄·叶云裳·上官萤…). 복합 토큰(刘颚_赵逵_…_最高)은 일부러 넣지 않음 — 최대치 조합이라 단일로 매길 수 없다.
	internal static Dictionary<string, string> MemberCnTable()
	{
		Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.Ordinal);
		m["\u5927\u5E08\u5144"] = "brother1"; // 大师兄
		m["\u4E8C\u5E08\u5144"] = "brother2"; // 二师兄
		m["\u4E09\u5E08\u5144"] = "brother3"; // 三师兄
		m["\u56DB\u5E08\u5144"] = "brother4"; // 四师兄
		m["\u638C\u95E8\u4EBA"] = "master";     // 掌门人
		m["\u5C0F\u5E08\u59B9"] = "sister1";   // 小师妹
		m["\u745E\u674F"] = "girl1";           // 瑞杏
		m["\u53F6\u4E91\u88F3"] = "girl2";     // 叶云裳
		m["\u9F99\u6E58"] = "girl4";           // 龙湘
		m["\u865E\u5C0F\u6885"] = "girl5";     // 虞小梅
		m["\u590F\u4FAF\u5170"] = "girl6";     // 夏侯兰
		m["\u90C1\u7AF9"] = "girl7";           // 郁竹
		m["\u9B4F\u83CA"] = "girl8";           // 魏菊
		m["\u4E0A\u5B98\u8424"] = "girl9";     // 上官萤
		m["\u53F6\u4E91\u821F"] = "special3";  // 叶云舟
		m["\u6A0A\u5578\u5929"] = "special4";  // 樊啸天
		m["\u4E07\u91CC\u9E4F\u7A0B"] = "special6"; // 万里鹏程
		m["\u5218\u989A"] = "special1";        // 刘颚
		m["\u9F99\u6E0A"] = "special2";        // 龙渊
		m["\u5357\u5BAB\u6DF1"] = "special102"; // 南宫深
		m["\u5357\u5BAB\u6D45"] = "special103"; // 南宫浅
		m["\u5C39\u5FD7\u5E73"] = "special205"; // 尹志平
		m["\u798F\u97EB"] = "special206";      // 福韫
		m["\u738B\u4E8C\u58EE"] = "special401"; // 王二壮
		m["\u8D75\u9035"] = "special403";      // 赵逵
		m["\u4E39\u971E\u5B50"] = "special404"; // 丹霞子
		m["\u7533\u5C60\u9F99"] = "special405"; // 申屠龙
		m["\u8F66\u8F69\u8F85"] = "special409"; // 车轩辕
		m["\u5B8B\u60B2"] = "special800";      // 宋悲
		m["\u89E3\u65E0\u5C18"] = "special808"; // 解无尘
		m["\u674E\u5BCC\u8D35"] = "special809"; // 李富贵
		m["\u745E\u7B19"] = "special999";      // 瑞笙
		return m;
	}

	// 눈금 집단 — 2=연인 후보, 1=당문 가족, 0=그 밖(강호 단계판). 그 밖의 인물(葉雲舟·樊嘯天·瑞笙…)은 id에 없으므로 자동 0.
	internal static int ScaleGroup(string id, string memberCn)
	{
		if (!string.IsNullOrEmpty(id))
		{
			if (HeroineIds.Contains(id) || id.StartsWith("girl2_") || id.StartsWith("girl5_"))
			{
				return 2;
			}
			if (FamilyIds.Contains(id))
			{
				return 1;
			}
			return 0;
		}
		if (!string.IsNullOrEmpty(memberCn))
		{
			if (HeroineMembersCn.Contains(memberCn) || memberCn.StartsWith("葉雲裳") || memberCn.StartsWith("虞小梅"))
			{
				return 2;
			}
			if (FamilyMembersCn.Contains(memberCn))
			{
				return 1;
			}
		}
		return 0;
	}

	// 강호 단계판 인덱스 0~5 — 경계값(5/10/20/30/40)은 그 값에 도달한 것으로 친다.
	internal static int TierIndex(int value)
	{
		if (value < 5) { return 0; }
		if (value < 10) { return 1; }
		if (value < 20) { return 2; }
		if (value < 30) { return 3; }
		if (value < 40) { return 4; }
		return 5;
	}

	// 당문 가족 층위 0~4 — 경계(15/30/40/50)는 위 대사 앵커에서 실측. 도달 시 상승.
	internal static int FamilyTier(int value)
	{
		if (value < 15) { return 0; }
		if (value < 30) { return 1; }
		if (value < 40) { return 2; }
		if (value < 50) { return 3; }
		return 4;
	}

	// 연인 후보 층위 0~6 — 경계(10/20/30/40/50/65)는 위 대사 앵커에서 실측. 도달 시 상승.
	internal static int LoverTier(int value)
	{
		if (value < 10) { return 0; }
		if (value < 20) { return 1; }
		if (value < 30) { return 2; }
		if (value < 40) { return 3; }
		if (value < 50) { return 4; }
		if (value < 65) { return 5; }
		return 6;
	}


	// 문파 표시명 해석 훅(code → 그 언어의 이름, null이면 표의 한국어 사용). ChatPlugin이 Flag/Name/<code> 조회로 채운다.
	internal static Func<string, string> FactionName;

	// participants — [RelationshipStatType 열거 멤버 이름(한자), 인물 id, 표시 이름] 쌍 목록. 멤버 기준 중복 제거, 없는 값은 줄 자체를 만들지 않는다.
	// mental — 심상 값. 읽지 못하면 null. factions — 한국어 문파명 → 값(0이 아닌 것만 한 줄로 합친다).
	// loverName — 마음에 둔 사람 표시 이름(호출 측이 언어별로 해석해 전달; 없으면 null → 줄 생략).
	// interact — 멤버 이름 → 인물지 개방 문단 수(1~4, GameProgress.IntroUnlockCount). 열전 본문 구조가 곧 교류 기록이라 이 눈금을 쓴다:
	//   1=평판만(열전1) · 2=과거·사연(열전2) · 3=비밀·정체(열전3) · 4=당신과의 관계까지(열전4, 호감 100). 없으면(null/범위 밖) 교류 줄 생략.
	internal static List<string> Format(Dictionary<string, int> relationship, int? mental, Dictionary<string, int> factions, List<string[]> participants, string playerName, string loverName, Dictionary<string, int> interact)
	{
		List<string> lines = new List<string>();
		if (string.IsNullOrEmpty(playerName))
		{
			playerName = "조활";
		}
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		bool hasOutsider = false;
		bool hasFamily = false;
		bool hasRomance = false;
		bool hasInteract = false;
		if (relationship != null && participants != null)
		{
			for (int i = 0; i < participants.Count; i++)
			{
				string[] p = participants[i];
				if (p == null || p.Length < 2 || string.IsNullOrEmpty(p[0]) || string.IsNullOrEmpty(p[2]))
				{
					continue;
				}
				if (!seen.Add(p[0]))
				{
					continue;
				}
				int value;
				if (relationship.TryGetValue(p[0], out value))
				{
					// 집단별 층위(0.54.5) — 관계 줄에 자기 집단의 눈금 이름을 붙인다: 가족의 정(rel.fam*) / 연애 진행(rel.rom*) / 강호 사다리(rel.tier*).
					int group = ScaleGroup((p.Length > 1) ? p[1] : null, p[0]);
					string line;
					if (group == 2)
					{
						line = L10n.F("rel.favor_tier", p[2], PromptBuilder.Ga(p[2]), playerName, value, L10n.T("rel.rom" + LoverTier(value)));
						hasRomance = true;
					}
					else if (group == 1)
					{
						line = L10n.F("rel.favor_tier", p[2], PromptBuilder.Ga(p[2]), playerName, value, L10n.T("rel.fam" + FamilyTier(value)));
						hasFamily = true;
					}
					else
					{
						// 강호 인물 — 수치만 놓고 당문·연인 눈금과 비교하지 못하게 단계 이름을 함께 적는다(rel.tier0~5).
						line = L10n.F("rel.favor_tier", p[2], PromptBuilder.Ga(p[2]), playerName, value, L10n.T("rel.tier" + TierIndex(value)));
						hasOutsider = true;
					}
					// 교류 수준(0.54.7) — 인물지를 몇 문단까지 읽었는가 = 실제로 나눈 교류의 깊이. 관계 줄 끝에 덧붙인다.
					int paras;
					if (interact != null && interact.TryGetValue(p[0], out paras) && paras >= 1 && paras <= 4)
					{
						line += L10n.F("rel.interact" + paras, p[2], PromptBuilder.Ga(p[2]));
						hasInteract = true;
					}
					lines.Add(line);
				}
			}
		}
		if (!string.IsNullOrEmpty(loverName))
		{
			lines.Add(L10n.F("rel.lover", playerName, loverName));
		}
		if (hasFamily)
		{
			lines.Add(L10n.T("rel.fam_legend"));
		}
		if (hasRomance)
		{
			lines.Add(L10n.T("rel.rom_legend"));
		}
		if (hasOutsider)
		{
			lines.Add(L10n.T("rel.tier_legend"));
		}
		if (hasInteract)
		{
			lines.Add(L10n.T("rel.interact_legend"));
		}
		if (mental.HasValue)
		{
			lines.Add(L10n.F("rel.mental", playerName, mental.Value));
		}
		if (factions != null && factions.Count > 0)
		{
			List<string> parts = new List<string>();
			for (int f = 0; f < FactionFlags.Length; f++)
			{
				int state;
				if (factions.TryGetValue(FactionFlags[f][1], out state) && state != 0)
				{
					string fname = (FactionName != null) ? FactionName(FactionFlags[f][0]) : null;
					if (string.IsNullOrEmpty(fname))
					{
						fname = FactionFlags[f][1];
					}
					parts.Add(fname + " " + state);
				}
			}
			if (parts.Count > 0)
			{
				lines.Add(L10n.T("rel.faction_hdr") + string.Join(" · ", parts.ToArray()));
			}
		}
		return (lines.Count > 0) ? lines : null;
	}
}
