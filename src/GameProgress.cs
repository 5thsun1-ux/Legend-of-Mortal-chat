using System;
using System.Collections.Generic;
using System.Reflection;

namespace LOMChat;

// 시스템 프롬프트를 조립할 때 게임 코드(PlayerStatManagerData)를 직접 참조해 «이번 회차가 어디까지 진행됐는지»를 읽는다.
// 이 모드는 게임 어셈블리를 참조하지 않으므로(독립 모드 원칙) 리플렉션으로만 읽는다. 실패에는 조용히 빈 결과를 돌려 대화는 그대로 동작한다.
// 실물 검증된 위치(2026-11-18, Mortal.Core.DLL):
//   Mortal.Core.PlayerStatManagerData (ScriptableObject) · static prop Instance
//   · prop StoryKeyList : List<string>(이번 회차에 본 LegendInfo 기록 키, 경험한 순서 그대로)
//   · prop GameTime → Mortal.Core.GameTime · field Year/Month:Int32 · field Stage:MonthStageType(1~3)
// 게임 데이터에 접근하므로 Capture()은 반드시 메인 스레드(UI 코드의 Update/BuildSystem)에서 호출해야 한다.
internal static class GameProgress
{
	private const string TypeName = "Mortal.Core.PlayerStatManagerData";

	private static Type _statType;

	private static Type _locType;

	private static MethodInfo _getString;

	// 진단 한 줄씩 남기는 곳(ChatPlugin이 연결). 첫 성공/실패에 한 번씩만 써서 로그를 뒤덮지 않는다.
	internal static Action<string> Log;

	private static bool _loggedNoInstance;

	private static bool _loggedKeys;

	// 세이브가 없으면 null. 있으면 경험한 기록 키 목록(오래된 순)과 날짜를 담는다.
	internal sealed class Snapshot
	{
		// 커피모드의 PlayerStatManagerData.StoryKeyList. LegendInfo/<key> 기록을 본 순서 그대로 담겨 있다.
		internal List<string> StoryKeys = new List<string>();

		// 예: "4년 2월 하순". 세이브가 없거나 읽지 못하면 빈 문자열.
		internal string Date = string.Empty;

		// [관계와 수치](0.52.0) — RelationshipStatType 열거 멤버 이름(한자) → 호감도 원시 값(0~100). 실패 시 빈 사전.
		internal Dictionary<string, int> Relationship = new Dictionary<string, int>(StringComparer.Ordinal);

		// 심상(心相). 읽지 못하면 null.
		internal int? Mental;

		// 문파 호감도 — 한국어 문파명 → 값. 실패 시 빈 사전.
		internal Dictionary<string, int> Factions = new Dictionary<string, int>(StringComparer.Ordinal);

		// 마음에 둔 사람(心上人, 0.53.0) — Stats.Get(GameStatType 25=愛人).Value. 0~8은 RelationText.LoverIds 순서 인덱스, 읽지 못하면 null.
		internal int? LoverIndex;

		// 인물지 개방(0.54.3) — Relationships.Get(member).Active가 true인 RelationshipStatType 멤버 집합. 게임 소셜 창도 이 인물만 목록에 띄운다(만남 여부).
		internal HashSet<string> Met = new HashSet<string>(StringComparer.Ordinal);

		// 서장 플래그(MissionManagerData.GetFlag("Prologue").State==1) — 살아 있으면 인물지 탭이 2개 상한(게임 SocialStatPanel 규칙).
		internal bool Prologue;
	}

	internal static Snapshot Capture()
	{
		try
		{
			object instance = Instance();
			if (instance == null)
			{
				return null;
			}
			Snapshot snapshot = new Snapshot();
			object keys = Read(instance, "StoryKeyList");
			IEnumerable<string> enumerable = keys as IEnumerable<string>;
			if (enumerable != null)
			{
				foreach (string k in enumerable)
				{
					if (!string.IsNullOrEmpty(k))
					{
						snapshot.StoryKeys.Add(k);
					}
				}
			}
			object time = Read(instance, "GameTime");
			if (time != null)
			{
				int year = AsInt(Read(time, "Year"), 0);
				int month = AsInt(Read(time, "Month"), 0);
				int stage = AsInt(Read(time, "Stage"), 1);
				if (year > 0 && month > 0)
				{
					string stageText = (stage == 3) ? L10n.T("date.l") : ((stage == 2) ? L10n.T("date.m") : L10n.T("date.e"));
					snapshot.Date = L10n.F("date.fmt", year, month, stageText);
				}
			}
			if (snapshot.StoryKeys.Count == 0 && snapshot.Date.Length == 0)
			{
				return null;
			}
			ReadRelations(instance, snapshot);
			ReadMental(instance, snapshot);
			ReadFactions(snapshot);
			ReadLover(instance, snapshot);
			ReadPrologue(snapshot);
			if (!_loggedKeys)
			{
				_loggedKeys = true;
				Log?.Invoke("[경험 기록] 세이브 읽기 성공 — 스토리 키 " + snapshot.StoryKeys.Count + "개 · 날짜 " + (snapshot.Date.Length > 0 ? snapshot.Date : "(없음)"));
			}
			return snapshot;
		}
		catch (Exception ex)
		{
			Diag("포착한 예외(원인 확인 필요): " + ex.Message);
			return null;
		}
	}

	// 팩에 없는 LegendInfo 기록을 게임 언어 테이블에서 즉석으로 읽는다(커피모드가 쓰는 것과 같은 소스). 메인 스레드 전용.
	// 키가 없으면 빈 문자열 — 커피모드의 StoryScripts.Legend와 동일하게 «키가 그대로 돌아오면 없음» 처리한다.
	internal static string LegendText(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		return TableText("LegendInfo/" + key);
	}

	// 0.53.0(언어 전환) — LegendInfo 한정 없이 게임 언어 테이블의 아무 키나 읽는다(TextSource가 일본어 모드에서 사용).
	// JPMOD가 설치된 게임에서는 같은 호출이 일본어로 돌아온다. 실패·없음은 빈 문자열.
	internal static string TableText(string fullKey)
	{
		if (string.IsNullOrEmpty(fullKey))
		{
			return string.Empty;
		}
		try
		{
			object manager = ReadStatic(LocalizationType(), "Instance");
			if (manager == null)
			{
				return string.Empty;
			}
			object resolver = Read(manager, "LocaleResolver");
			if (resolver == null)
			{
				return string.Empty;
			}
			MethodInfo method = _getString ?? (_getString = resolver.GetType().GetMethod("GetString", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { typeof(string) }, null));
			if (method == null)
			{
				return string.Empty;
			}
			object value = method.Invoke(resolver, new object[1] { fullKey });
			string text = value as string;
			if (string.IsNullOrWhiteSpace(text) || text == fullKey)
			{
				return string.Empty;
			}
			return text;
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	private static Type LocalizationType()
	{
		if (_locType == null)
		{
			_locType = FindType("Mortal.Core.LocalizationManager") ?? FindBySimpleName("LocalizationManager");
		}
		return _locType;
	}

	// ── [관계와 수치] 읽기 경로(0.52.0 — 커피모드가 반영하던 호감도·심상) ─────────────────────────
	// 실물 검증된 구조(Mortal.Core.DLL, 2026-11-19 메타데이터 확인):
	//   PlayerStatManagerData.Relationships : RelationshipData · meth Get(RelationshipStatType) → { Value:Int32(0~100), Active }
	//   PlayerStatManagerData.Stats        : PlayerStatData   · meth Get(GameStatType)         → GameStat { Value }
	//     — 심상(心相)은 GameStatType의 값 6(心理衛生) 항목. 게임 표기 «심상»은 언어 테이블 System/Header/Mental·기능 설명문 실측.
	//   MissionManagerData.Instance.FlagsCollection : FlagCollectionData[] · meth Get(string) → FlagData { State:Int32(공개 필드) }
	//     — 문파 호감도 플래그 H00001~H02003(이름 표기는 게임 Flag/Name 테이블과 동일, RelationText.FactionFlags).
	// 모두 메인 스레드 전용. 일부 실패는 조용히 건너뛴다(해당 줄만 프롬프트에서 빠지고 대화는 그대로 동작).

	private static Type _relType;

	private static bool _loggedRelRelationship;

	private static bool _loggedRelMental;

	private static bool _loggedRelFactions;

	private static bool _loggedRelLover;

	// 인물 호감도: RelationshipStatType 전 멤버별 Relationships.Get(member).Value.
	// 열거 멤버 이름(한자)은 persona json의 "member"(예: 小師妹)와 동일 문자열이라 그대로 대조한다.
	private static void ReadRelations(object instance, Snapshot snapshot)
	{
		try
		{
			object rel = Read(instance, "Relationships");
			if (rel == null)
			{
				return;
			}
			Type enumType = RelationshipType();
			if (enumType == null)
			{
				return;
			}
			MethodInfo method = rel.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { enumType }, null);
			if (method == null)
			{
				return;
			}
			string[] names = Enum.GetNames(enumType);
			for (int i = 0; i < names.Length; i++)
			{
				try
				{
					object enumValue = Enum.Parse(enumType, names[i]);
					object stat = method.Invoke(rel, new object[1] { enumValue });
					if (stat == null)
					{
						continue;
					}
					object value = Read(stat, "Value");
					if (value != null)
					{
						snapshot.Relationship[names[i]] = Convert.ToInt32(value);
					}
					object active = Read(stat, "Active");
					if (active != null && Convert.ToBoolean(active))
					{
						snapshot.Met.Add(names[i]);
					}
				}
				catch (Exception)
				{
				}
			}
			if (!_loggedRelRelationship)
			{
				_loggedRelRelationship = true;
				Log?.Invoke("[관계 수치] 인물 호감도 " + snapshot.Relationship.Count + "개 읽음");
			}
		}
		catch (Exception)
		{
		}
	}

	private static Type RelationshipType()
	{
		if (_relType == null)
		{
			_relType = FindType("Mortal.Core.RelationshipStatType") ?? FindBySimpleName("RelationshipStatType");
		}
		return _relType;
	}

	// 심상: Stats.Get(GameStatType=6).Value. 한자 리터럴은 소스에 두지 않고 열거의 숫자 값으로 찾는다(인코딩 사고 방지).
	private static void ReadMental(object instance, Snapshot snapshot)
	{
		try
		{
			object stats = Read(instance, "Stats");
			if (stats == null)
			{
				return;
			}
			Type enumType = FindType("Mortal.Core.GameStatType") ?? FindBySimpleName("GameStatType");
			if (enumType == null)
			{
				return;
			}
			Array values = Enum.GetValues(enumType);
			for (int i = 0; i < values.Length; i++)
			{
				object v = values.GetValue(i);
				if (Convert.ToInt32(v) != 6)
				{
					continue;
				}
				MethodInfo method = stats.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { enumType }, null);
				if (method == null)
				{
					return;
				}
				object stat = method.Invoke(stats, new object[1] { v });
				if (stat == null)
				{
					return;
				}
				object value = Read(stat, "Value");
				if (value == null)
				{
					return;
				}
				snapshot.Mental = Convert.ToInt32(value);
				if (!_loggedRelMental)
				{
					_loggedRelMental = true;
					Log?.Invoke("[관계 수치] 심상 읽음: " + snapshot.Mental.Value);
				}
				return;
			}
		}
		catch (Exception)
		{
		}
	}

	// 문파 호감도: FlagsCollection 안의 어느 컬렉션에서든 H 플래그가 보이면 그 State를 쓴다.
	private static void ReadFactions(Snapshot snapshot)
	{
		try
		{
			Type mgrType = FindType("Mortal.Core.MissionManagerData") ?? FindBySimpleName("MissionManagerData");
			if (mgrType == null)
			{
				return;
			}
			object mgr = ReadStatic(mgrType, "Instance");
			if (mgr == null)
			{
				return;
			}
			Array colls = Read(mgr, "FlagsCollection") as Array;
			if (colls == null)
			{
				return;
			}
			for (int f = 0; f < RelationText.FactionFlags.Length; f++)
			{
				string code = RelationText.FactionFlags[f][0];
				for (int i = 0; i < colls.Length; i++)
				{
					object coll = colls.GetValue(i);
					if (coll == null)
					{
						continue;
					}
					try
					{
						MethodInfo method = coll.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { typeof(string) }, null);
						if (method == null)
						{
							continue;
						}
						object flagData = method.Invoke(coll, new object[1] { code });
						if (flagData == null)
						{
							continue;
						}
						object state = Read(flagData, "State");
						if (state != null)
						{
							snapshot.Factions[RelationText.FactionFlags[f][1]] = Convert.ToInt32(state);
							break;
						}
					}
					catch (Exception)
					{
					}
				}
			}
			if (!_loggedRelFactions)
			{
				_loggedRelFactions = true;
				Log?.Invoke("[관계 수치] 문파 호감도 " + snapshot.Factions.Count + "/12 읽음");
			}
		}
		catch (Exception)
		{
		}
	}

	// 서장 플래그: MissionManagerData.Instance.GetFlag("Prologue").State == 1 — 게임 SocialStatPanel이 이 플래그로 인물지 탭을 2개에 제한한다(실측 2026-11-20).
	private static void ReadPrologue(Snapshot snapshot)
	{
		try
		{
			Type mgrType = FindType("Mortal.Core.MissionManagerData") ?? FindBySimpleName("MissionManagerData");
			if (mgrType == null)
			{
				return;
			}
			object mgr = ReadStatic(mgrType, "Instance");
			if (mgr == null)
			{
				return;
			}
			MethodInfo getFlag = mgr.GetType().GetMethod("GetFlag", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { typeof(string) }, null);
			if (getFlag == null)
			{
				return;
			}
			object flagData = getFlag.Invoke(mgr, new object[1] { "Prologue" });
			if (flagData == null)
			{
				return;
			}
			object state = Read(flagData, "State");
			snapshot.Prologue = (state != null && Convert.ToInt32(state) == 1);
		}
		catch (Exception)
		{
		}
	}

	// ── 이벤트 플래그 조회(0.56.0 — [공략 진행 — 이벤트 플래그] 블록) ─────────────────────
	// 게임 코드 실측(decompilate, flags/asm_flag.txt)으로 확인된 두 경로:
	//   · Mortal.Core.MissionManagerData.FlagsCollection : FlagCollectionData[] · Get(code) → FlagData{State:Int32} — M/S/B/C/A 계열
	//   · Mortal.Story.CheckPointManager.Instance.Switch(name) : Int32 — E/G 체크포인트 스위치(lua 분기가 쓰는 그 호출)
	// 같은 코드라도 어느 쪽에 들어앉는지는 제각각이라(E/G가 플래그 컬렉션에도 보이는 경우 확인) 두 경로를 다 보고 0이 아닌 쪽을 택한다.
	// 어느 쪽에도 없으면 null — 세이브에 없는 이벤트이므로 프롬프트 줄 자체를 만들지 않는다. 캐시 30초(BuildSystem이 한 번에 수십 코드를 묻는다).
	private static readonly Dictionary<string, int?> _flagCache = new Dictionary<string, int?>(StringComparer.Ordinal);

	private static double _flagCacheStamp = -1.0;

	private const double FlagTtlSec = 30.0;

	internal static int? TryFlagState(string code)
	{
		if (string.IsNullOrEmpty(code))
		{
			return null;
		}
		try
		{
			double now = Environment.TickCount / 1000.0;
			if (_flagCacheStamp < 0 || now - _flagCacheStamp > FlagTtlSec || now < _flagCacheStamp)
			{
				_flagCache.Clear();
				_flagCacheStamp = now;
			}
			int? hit;
			if (_flagCache.TryGetValue(code, out hit))
			{
				return hit;
			}
			int? value = ReadFlagState(code);
			_flagCache[code] = value;
			return value;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static int? ReadFlagState(string code)
	{
		bool checkpointFirst = code[0] == 'E' || code[0] == 'G';
		int? a = checkpointFirst ? SwitchValue(code) : CollectionState(code);
		int? b = checkpointFirst ? CollectionState(code) : SwitchValue(code);
		if (a.HasValue && a.Value != 0)
		{
			return a;
		}
		if (b.HasValue && b.Value != 0)
		{
			return b;
		}
		return a ?? b;
	}

	private static int? CollectionState(string code)
	{
		Type mgrType = FindType("Mortal.Core.MissionManagerData") ?? FindBySimpleName("MissionManagerData");
		if (mgrType == null)
		{
			return null;
		}
		object mgr = ReadStatic(mgrType, "Instance");
		if (mgr == null)
		{
			return null;
		}
		Array colls = Read(mgr, "FlagsCollection") as Array;
		if (colls == null)
		{
			return null;
		}
		for (int i = 0; i < colls.Length; i++)
		{
			object coll = colls.GetValue(i);
			if (coll == null)
			{
				continue;
			}
			try
			{
				MethodInfo method = coll.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { typeof(string) }, null);
				if (method == null)
				{
					continue;
				}
				object flagData = method.Invoke(coll, new object[1] { code });
				if (flagData == null)
				{
					continue;
				}
				object state = Read(flagData, "State");
				if (state != null)
				{
					return Convert.ToInt32(state);
				}
			}
			catch (Exception)
			{
			}
		}
		return null;
	}

	private static Type _cpType;

	private static MethodInfo _switchMethod;

	private static int? SwitchValue(string code)
	{
		if (_cpType == null)
		{
			_cpType = FindType("Mortal.Story.CheckPointManager") ?? FindBySimpleName("CheckPointManager");
			if (_cpType == null)
			{
				return null;
			}
		}
		object mgr = ReadStatic(_cpType, "Instance");
		if (mgr == null)
		{
			return null;
		}
		MethodInfo method = _switchMethod ?? (_switchMethod = mgr.GetType().GetMethod("Switch", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { typeof(string) }, null));
		if (method == null)
		{
			return null;
		}
		try
		{
			object v = method.Invoke(mgr, new object[1] { code });
			if (v == null)
			{
				return null;
			}
			return Convert.ToInt32(v);
		}
		catch (Exception)
		{
			return null;
		}
	}

	// 인물지 개방 문단 수 — 게임 SocialStatPanel.UpdateCharacterInfoToggle 규칙을 그대로 재현(실측 2026-11-20, 디컴파일 대조):
	//   등급 = 호감도/10 → 0~3:1문단(CharacterIntro1) · 4~6:2문단(+Intro2) · 7~9:3문단(+Intro3) · 10(호감 100):4문단(+Intro4).
	//   단 서장(Prologue) 플래그가 살아 있으면 문단 수와 무관하게 2개 상한. 미등록 인물(Active=false)은 0.
	// member가 없거나 열거에 없는 인물은 -1(판정 불가 → 제한 없음, 팩 자료 그대로 사용). 반환값 k는 CharacterIntro1..k의 개수.
	internal static int IntroUnlockCount(string member, Snapshot snapshot)
	{
		if (snapshot == null || string.IsNullOrEmpty(member))
		{
			return -1;
		}
		if (!snapshot.Met.Contains(member))
		{
			return 0;
		}
		int value = 0;
		snapshot.Relationship.TryGetValue(member, out value);
		int level = value / 10;
		int num = (level <= 3) ? 1 : ((level >= 4 && level <= 6) ? 2 : ((level < 7 || level > 9) ? 4 : 3));
		if (num >= 2 && snapshot.Prologue)
		{
			num = 2;
		}
		return num;
	}

	// 마음에 둔 사람(心上人): Stats.Get(GameStatType=25=愛人).Value — 0~8은 RelationText.LoverIds 순서 인덱스.
	// 값 근거: 게임 자체 문자열 Story/M_Lover_00~08 «心上人已变为X» 대응표(2026-11-19 실측) + 커피모드 프롬프트 «心上人是 0 到 8».
	private static void ReadLover(object instance, Snapshot snapshot)
	{
		try
		{
			object stats = Read(instance, "Stats");
			if (stats == null)
			{
				return;
			}
			Type enumType = FindType("Mortal.Core.GameStatType") ?? FindBySimpleName("GameStatType");
			if (enumType == null)
			{
				return;
			}
			Array values = Enum.GetValues(enumType);
			for (int i = 0; i < values.Length; i++)
			{
				object v = values.GetValue(i);
				if (Convert.ToInt32(v) != 25)
				{
					continue;
				}
				MethodInfo method = stats.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.Public, null, new Type[1] { enumType }, null);
				if (method == null)
				{
					return;
				}
				object stat = method.Invoke(stats, new object[1] { v });
				if (stat == null)
				{
					return;
				}
				object value = Read(stat, "Value");
				if (value == null)
				{
					return;
				}
				snapshot.LoverIndex = Convert.ToInt32(value);
				if (!_loggedRelLover)
				{
					_loggedRelLover = true;
					Log?.Invoke("[관계 수치] 마음에 둔 사람 읽음: " + snapshot.LoverIndex.Value);
				}
				return;
			}
		}
		catch (Exception)
		{
		}
	}

	private static object Instance()
	{
		if (_statType == null)
		{
			_statType = FindType(TypeName) ?? FindBySimpleName("PlayerStatManagerData");
			if (_statType == null)
			{
				Diag("PlayerStatManagerData 타입을 찾지 못함 — 경험 기록·날짜 항목 없이 동작 계속");
				return null;
			}
			Log?.Invoke("[경험 기록] 타입 확인: " + _statType.FullName + " (" + _statType.Assembly.GetName().Name + ")");
		}
		object instance = ReadStatic(_statType, "Instance");
		if (instance == null && !_loggedNoInstance)
		{
			// 타이틀 화면·세이브 로드 전에는 정상이다. 한 번만 알리고 이후엔 침묵(성공하면 성공 로그가 뜬다).
			_loggedNoInstance = true;
			Log?.Invoke("[경험 기록] Instance 없음 — 세이브를 불러온 뒤에는 자동으로 다시 시도");
		}
		return instance;
	}

	// [게임 안의 최근 대화](0.57.7) — 게임 자체 «회상» 로그: Mortal.Core.StoryLogData.Entries(정적·추가 순=시간순, 세이브 GameSave.StoryLogs에 저장).
	// StoryLogEntry { Type(열거형 Story/Text/...), Key, Speaker(인물 id), Args, Text(현재 언어로 렌더된 값) }. 커피모드가 LastSpeaker에서 같은 경로 쓴 것 확인.
	// 본문 규칙(0.58.7): Type=="Story"만 쓴다. 본문은 e.Text에 들어오지 않고 Key로 localize되는 경우가 많다(2026-11-24 실측 — player 행이 있는데도 Text가 비어 매칭 0).
	//   → Text가 비면 keyToText(Key)로 해석한다(Caller가 팩 dialogue.txt + 언어 테이블로 풀어준다).
	// 회상은 «이번 회차에 화면으로 실제로 본 것»만 담기는 원본이라 나레이션·그 자리 다른 인물 대사가 곧 문맥이다(사용자 2026-11-24 — 상대·조활만 남기면 맥락 불가).
	//   → 최근 want행을 화자 필터 없이 그대로 돌려준다. 반환 { 화자 id, 본문 } 오래된→최신.
	// 반환 { 화자 id, 본문 } 오래된→최신. 리플렉션 실패·본문 해석 불가면 빈 목록.
	internal static List<string[]> RecentStoryDialogue(int want, Func<string, string> keyToText)
	{
		List<string[]> outp = new List<string[]>();
		try
		{
			Type t = FindType("Mortal.Core.StoryLogData") ?? FindBySimpleName("StoryLogData");
			if (t == null)
			{
				return outp;
			}
			System.Collections.IList entries = ReadStatic(t, "Entries") as System.Collections.IList;
			if (entries == null || entries.Count == 0)
			{
				Diag("[게임 안의 최근 대화] 회상 로그 비어 있음 — " + ((entries == null) ? "타입/Entries 리플렉션 실패" : "0건(이 세이브에 저장된 회상이 없음)"));
				return outp;
			}
			List<string[]> all = new List<string[]>(); // 회상 로그의 최근 Story 행 전체 (오래된→최신)
			bool dumped = false;
			for (int i2 = entries.Count - 1; i2 >= 0; i2--)
			{
				object e = entries[i2];
				if (e == null)
				{
					continue;
				}
				object typeVal = Read(e, "Type");
				string type = ((typeVal != null) ? typeVal.ToString() : string.Empty);
				if (type != "Story")
				{
					continue; // 선택·주사위·상태 변화 기록이 아니라 대사만 쓴다
				}
				string speaker = Read(e, "Speaker") as string;
				string text = Clean(Read(e, "Text") as string);
				string key = Read(e, "Key") as string;
				if (text.Length == 0 && !string.IsNullOrEmpty(key) && keyToText != null)
				{
					text = Clean(keyToText(key)); // 본문이 비면 Key로 localize(회상 UI가 실제로 쓰는 길)
				}
				if (text.Length == 0)
				{
					continue;
				}
				if (!dumped) // 첫 행만 한 번 — Key 규격·해석 성공 여부를 로그로 남겨 다음 감사 때 확인한다.
				{
					dumped = true;
					Diag("[게임 안의 최근 대화] 회상 해석 첫 행 — 화자=" + (speaker ?? "-") + " · 키=" + (key ?? "-") + " · 이 한 줄 본문 " + text.Length + "자");
				}
				all.Insert(0, new string[2] { speaker ?? string.Empty, text }); // 화자·나레이션 모두 문맥 — 걸러 쓰지 않는다
				if (all.Count >= want)
				{
					break;
				}
			}
			outp = all; // 회상은 이번 회차에 실제로 본 것만 담기는 원본 — 필터 없이 그대로(0.58.8)
			if (outp.Count == 0)
			{
				System.Text.StringBuilder sbD = new System.Text.StringBuilder();
				for (int d2 = Math.Max(0, entries.Count - 6); d2 < entries.Count; d2++)
				{
					object e2 = entries[d2];
					if (e2 == null)
					{
						continue;
					}
					object tv = Read(e2, "Type");
					sbD.Append((Read(e2, "Speaker") as string) ?? "-").Append('/').Append(tv).Append("  ");
				}
				Diag("[게임 안의 최근 대화] 회상 로그 쓸 행 없음 — 항목 " + entries.Count + " · 최근: " + sbD);
			}
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// [화자와의 최근 대화](0.58.11) — 회상 로그에서 이 인물(meId)이 말한 마지막 행을 찾아, 그 행의 윗 6줄 + 그 말 + 아랫 3줄(총 want행)을 { 화자 id, 본문 }로 돌려준다.
	// [게임 안의 최근 대화](화면 맨 끝 N줄)는 상대와 무관한 장면이 잡힐 수 있어 보완한다 — 둘 다 같은 회상 원본의 창이라 «이번 회차» 보증은 동일하다.
	// meId 발화가 회상에 없거나 해석 가능한 행이 2개 미만이면 빈 목록.
	internal static List<string[]> RecentDialogueAroundLastWith(string meId, int want, Func<string, string> keyToText, out string anchorKey, out List<string> windowKeys)
	{
		List<string[]> outp = new List<string[]>();
		windowKeys = new List<string>(); // 0.58.15 — 창 안의 모든 발화 키(오래된→최신). 앵커가 normal/미확인일 때 Caller가 표정을 거슬러 찾는다.
		anchorKey = string.Empty; // 앵커(그 인물의 마지막 발화)의 대사 키 — Caller가 LineMoods로 표정을 찾는다(0.58.12).
		try
		{
			if (string.IsNullOrEmpty(meId))
			{
				return outp;
			}
			Type t = FindType("Mortal.Core.StoryLogData") ?? FindBySimpleName("StoryLogData");
			if (t == null)
			{
				return outp;
			}
			System.Collections.IList entries = ReadStatic(t, "Entries") as System.Collections.IList;
			if (entries == null || entries.Count == 0)
			{
				return outp;
			}
			int anchorIdx = -1; // 이 인물이 말한 마지막 행
			for (int i2 = entries.Count - 1; i2 >= 0 && anchorIdx < 0; i2--)
			{
				object e = entries[i2];
				if (e == null)
				{
					continue;
				}
				object tv = Read(e, "Type");
				if (((tv != null) ? tv.ToString() : string.Empty) != "Story")
				{
					continue;
				}
				if ((Read(e, "Speaker") as string) == meId)
				{
					anchorIdx = i2;
					anchorKey = (Read(e, "Key") as string) ?? string.Empty;
				}
			}
			if (anchorIdx < 0)
			{
				Diag("[화자와의 최근 대화] 회상에 이 인물의 발화가 없음 — meId=" + meId + " · 항목 " + entries.Count);
				return outp;
			}
			int before = want - 4; // want=10 → 윗 6줄 · 앵커 1줄 · 아랫 3줄
			if (before < 0)
			{
				before = 0;
			}
			int lo = Math.Max(0, anchorIdx - before);
			int hi = Math.Min(entries.Count - 1, anchorIdx + 3);
			for (int i3 = lo; i3 <= hi; i3++)
			{
				object e = entries[i3];
				if (e == null)
				{
					continue;
				}
				object tv = Read(e, "Type");
				if (((tv != null) ? tv.ToString() : string.Empty) != "Story")
				{
					continue;
				}
				string speaker = Read(e, "Speaker") as string;
				string text = Clean(Read(e, "Text") as string);
				string key = Read(e, "Key") as string;
				if (!string.IsNullOrEmpty(key))
				{
					windowKeys.Add(key); // 0.58.15 — 본문 해석 실패와 무관하게 키는 남긴다(Caller가 LineMoods로 표정을 거슬러 찾는 용도)
				}
				if (text.Length == 0 && !string.IsNullOrEmpty(key) && keyToText != null)
				{
					text = Clean(keyToText(key));
				}
				if (text.Length == 0)
				{
					continue;
				}
				outp.Add(new string[2] { speaker ?? string.Empty, text });
			}
			Diag("[화자와의 최근 대화] 앵커 " + anchorIdx + "/" + entries.Count + " · 창 " + lo + "-" + hi + " · 유효 " + outp.Count + "행");
			if (outp.Count < 2)
			{
				outp.Clear();
			}
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// 리치텍스트 태그 제거 + 개행·연속 공백 정리(회상 본문 정규화).
	private static string Clean(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		string r = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
		r = r.Replace('\r', ' ').Replace('\n', ' ').Trim();
		while (r.IndexOf("  ") >= 0)
		{
			r = r.Replace("  ", " ");
		}
		return r;
	}

	// «읽은 대사» 색인(0.57.9) — Mortal.Core.ReadStorySystem.Instance._dicStoryIndex: 실제로 화면에서 본 적 있는 대사 키들(계정 단위 저장, 커피모드가 ExistKey로 쓰는 바로 그 표).
	// 스포일러 경계가 «경험» 이하일 때 조회·폴백 대사에서 안 본 분기/미래 장면을 걸러 쓴다. 리플렉션 실패 시 null(호출 쪽은 필터 생략).
	// 회차 실제 대사 키(0.58.0) — Mortal.Core.StoryLogData.Entries의 Key 값들. 이 세이브에 저장된 회상 로그 = «이번 회차에서 실제로 본 행»이라 회차 단위 필터에 정확하다.
	internal static List<string> StoryLogKeys()
	{
		List<string> outp = new List<string>();
		try
		{
			Type t = FindType("Mortal.Core.StoryLogData") ?? FindBySimpleName("StoryLogData");
			if (t == null)
			{
				return outp;
			}
			System.Collections.IList entries = ReadStatic(t, "Entries") as System.Collections.IList;
			if (entries == null)
			{
				return outp;
			}
			for (int i = 0; i < entries.Count && outp.Count < 4000; i++)
			{
				object e = entries[i];
				if (e == null)
				{
					continue;
				}
				string k = Read(e, "Key") as string;
				if (!string.IsNullOrEmpty(k))
				{
					outp.Add(k);
				}
			}
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// 이번 회차 LegendInfo 기록 키의 모든 접두사(0.58.0) — 라인 수준 색인을 못 쓸 때 장·장면 단위로 거르는 예비 기준.
	internal static HashSet<string> RunRecordPrefixes()
	{
		HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			Snapshot snap = Capture();
			if (snap == null || snap.StoryKeys == null)
			{
				return set;
			}
			for (int i = 0; i < snap.StoryKeys.Count; i++)
			{
				string k = snap.StoryKeys[i];
				if (string.IsNullOrEmpty(k))
				{
					continue;
				}
				set.Add(k);
				for (int j = k.Length - 1; j > 0; j--)
				{
					if (k[j] == '_')
					{
						set.Add(k.Substring(0, j));
					}
				}
			}
		}
		catch (Exception)
		{
		}
		return set;
	}

	// «읽은 대사» 색인 표본(0.58.1) — 값이 순번인지 시각인지 확인해 회차 경계로 쓸 수 있는지 판단하려는 진단용.
	internal static string DicSample()
	{
		try
		{
			Type t = FindType("Mortal.Core.ReadStorySystem") ?? FindBySimpleName("ReadStorySystem");
			if (t == null)
			{
				return "타입 없음";
			}
			object inst = ReadStatic(t, "Instance") ?? ReadStatic(t, "_instance");
			if (inst == null)
			{
				return "인스턴스 없음";
			}
			System.Collections.IDictionary dic = Read(inst, "_dicStoryIndex") as System.Collections.IDictionary;
			if (dic == null)
			{
				return "dic 필드 없음";
			}
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.Append("n=").Append(dic.Count).Append(" · ");
			int c = 0;
			foreach (System.Collections.DictionaryEntry de in dic)
			{
				if (c++ >= 4)
				{
					break;
				}
				sb.Append(de.Key).Append('=').Append(de.Value).Append('(').Append((de.Value != null) ? de.Value.GetType().Name : "null").Append(") ");
			}
			return sb.ToString();
		}
		catch (Exception e)
		{
			return "오류 " + e.Message;
		}
	}

	internal static HashSet<string> SeenStoryKeys()
	{
		try
		{
			Type t = FindType("Mortal.Core.ReadStorySystem") ?? FindBySimpleName("ReadStorySystem");
			if (t == null)
			{
				return null;
			}
			object inst = ReadStatic(t, "Instance") ?? ReadStatic(t, "_instance");
			if (inst == null)
			{
				return null;
			}
			System.Collections.IDictionary dic = Read(inst, "_dicStoryIndex") as System.Collections.IDictionary;
			if (dic == null || dic.Count == 0)
			{
				return null;
			}
			HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
			foreach (object k in dic.Keys)
			{
				string s = k as string;
				if (!string.IsNullOrEmpty(s))
				{
					set.Add(s);
				}
			}
			return (set.Count > 0) ? set : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static Type FindType(string fullName)
	{
		try
		{
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			for (int i = 0; i < assemblies.Length; i++)
			{
				Type type = null;
				try
				{
					type = assemblies[i].GetType(fullName, throwOnError: false);
				}
				catch (Exception)
				{
				}
				if (type != null)
				{
					return type;
				}
			}
		}
		catch (Exception)
		{
		}
		return null;
	}

	// 게임이 나중에 네임스페이스를 정리해도 이름 하나로 찾을 수 있게 하는 예비 경로. GetTypes()는 무거워 전명 실패 시 한 번만 돈다.
	private static Type FindBySimpleName(string simpleName)
	{
		try
		{
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			for (int i = 0; i < assemblies.Length; i++)
			{
				Type[] types = null;
				try
				{
					types = assemblies[i].GetTypes();
				}
				catch (Exception)
				{
					continue;
				}
				for (int j = 0; j < types.Length; j++)
				{
					if (types[j].Name == simpleName)
					{
						return types[j];
					}
				}
			}
		}
		catch (Exception)
		{
		}
		return null;
	}

	private static object ReadStatic(Type type, string name)
	{
		try
		{
			PropertyInfo property = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
			{
				return property.GetValue(null, null);
			}
			FieldInfo field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field.GetValue(null);
			}
		}
		catch (Exception)
		{
		}
		return null;
	}

	// 속성 → 필드 순으로 읽는다(Year·Month는 필드, StoryKeyList는 속성임이 실물 검증됨).
	private static object Read(object target, string name)
	{
		try
		{
			Type type = target.GetType();
			PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
			{
				return property.GetValue(target, null);
			}
			FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field.GetValue(target);
			}
		}
		catch (Exception)
		{
		}
		return null;
	}

	private static int AsInt(object value, int fallback)
	{
		try
		{
			if (value == null)
			{
				return fallback;
			}
			return Convert.ToInt32(value);
		}
		catch (Exception)
		{
			return fallback;
		}
	}

	private static void Diag(string message)
	{
		Log?.Invoke("[경험 기록] " + message);
	}
}
