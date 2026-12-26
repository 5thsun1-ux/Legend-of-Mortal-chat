using System.Collections.Generic;

namespace LOMChat;

internal sealed class PromptOptions
{
	internal int DataScope;

	internal int Explain;

	internal int TokenBudget = 4000;

	internal int Examples = 40;

	internal int IntroParas = 9;

	// 인물지 개방 제한(0.54.3) — 게임 소셜 창이 열어 둔 CharacterIntro 문단 수(GameProgress.IntroUnlockCount). -1이면 판정 불가로 제한 없음.
	internal int IntroUnlock = -1;

	internal int IntroChars = 100000;

	internal int WorldRows = 8;

	internal int WorldChars = 3000;

	internal bool Secretary;

	// 스포일러 허용(false면 앞전개·결말 단정 금지 지시). 기본 허용.
	internal bool Spoiler = true;

	// 스포일러 단계(0=방향만 1=경험범위 2=모두). 이 값이 있으면 Spoiler(bool)보다 우선.
	internal int SpoilerLevel = 2;

	internal string PersonaNote = string.Empty;

	internal string StoryNote = string.Empty;

	internal string InternalHits = string.Empty;

	internal string WebHits = string.Empty;

	internal string PlayerName = "조활";

	internal string UserName = "당문 제자";

	internal bool StageDirections = true;

	internal int Paragraphs = 3;

	// [당신과 조활이 함께 겪은 일] — 이번 회차 스토리 기록 중 그 인물이 그 자리에 있었던 항목(오래된 순).
	// 커피모드의 같은 항목에 대응. GameProgress(세이브 진행) + StoryLog(팩 대조)가 계산하고, 세이브가 없으면 null.
	internal List<string> WithLog;

	// [당신이 전해 들은 일] — 기록에 이름은 나오지만 그 자리는 아니었던 항목. 커피모드 대응.
	internal List<string> HeardLog;

	// [현재 상황]의 날짜 한 줄(예: "4년 2월 하순"). 세이브에서 읽었을 때만 채운다.
	internal string GameDate = string.Empty;

	// [관계와 수치](0.52.0) — 대화 인물의 호감도·심상·문파 호감도 줄(RelationText.Format). 없으면 null.
	internal List<string> RelationLines;

	// [호감도 단계의 실제 대사](0.54.8) — 지금 호감도로 이미 열린 이벤트에서 그 인물이 한 말 { 대사 키, 팩 원문 }(FavorLines.ForMember, 최대 12). 없으면 null.
	internal List<string[]> FavorExampleKeys;

	// [공략 진행 — 이벤트 플래그](0.56.0) — 여주인공별 이벤트 체크리스트 { 현재 언어 표시명, 플래그 코드, 값 문자열, 진행형("c") }(FlagTable + GameProgress.TryFlagState).
	// 히로인이 아니거나 게임 데이터가 없으면 null. 공략 확정 플래그(G110xx) 줄이 맨 앞에 정렬되어 있다.
	internal List<string[]> FlagRows;
	// [게임 안의 최근 이야기](0.57.5) — 세이브 스토리 기록 뒤쪽에서 뽑은 최신 사건 줄들(오래된→최신)
	internal List<string> RecentChat;
	// [게임 안의 최근 이야기](0.57.8) — 세이브 LegendInfo 기록 뒤쪽에서 뽑은 최신 사건 줄들(오래된→최신). [게임 안의 최근 대화]와 함께 쓴다.
	internal List<string> RecentStory;

	// [화자와의 최근 대화](0.58.11) — 회상 로그에서 지금 대화하는 인물과 마지막으로 말 나눈 행 기준 윗 6줄+그 말+아랫 3줄(총 10, 오래된→최신). 없으면 null.
	// [게임 안의 최근 대화]가 «화면 맨 끝»이라 상대와 무관한 장면일 수 있어 함께 넣는다 — 한쪽만으로는 상황 파악이 안 된다(사용자 2026-11-24).
	internal List<string> RecentWithMe;

	// [지금 감정](0.58.12) — 회상에서 확인한 «이 인물의 마지막 발언» 표정 코드(LineMoods). 알 수 없으면 null/빈 문자열.
	internal string LastMood;

	// [지금 감정] 예시 줄(0.58.15) — 그 표정의 실제 대사 최대 12개. ChatPlugin이 인물 전체 풀에서 뽑아 전달한다(말투 샘플 37줄로는 12개를 보장 못 함).
	internal List<string> LastMoodLines;

	// 관계 줄에서 쓴 «{이름}에게 느끼는 호감도: N/100 — 단계» 원문(favor 블록 헤더가 같은 문구를 쓰도록 재사용).
	internal string RelationHeadline;

	// 이 인물이 실제로 가진 전체 표정 코드(Portraits가 Addressables에서 자동 스캔한 초상 파일명 목록).
	// [표정 태그] 지시로 주입되고, 답변 끝의 [mood: 코드]를 이 목록과 대조해 초상을 바꾼다. 없거나 하나면 지시하지 않는다.
	internal List<string> MoodCodes;

	// [예전에 나눈 대화에서 찾은 말] — 세션 파일(전체 대화 기록)에서 이번 질문어로 검색한 관련 줄들(ArchiveSearch).
	// 압축·요약이 아니라 원문 인용이며, 최근 창에 이미 들어 있는 줄은 제외된다. 없으면 null.
	internal List<string> Recall;

	// «표정 사전» 단일 세션 모드(2026-11-19 요구 1-4) — 표정 선택을 위한 별도 호출은 폐지.
	// 말투 예시를 표정별 블록(〔코드〕 헤더)으로 정리해 사전처럼 제시하고, 맨 아래 지시로
	// «위 상황을 종합 판단 → 먼저 표정 결정 → 그 블록의 어휘만 사용 → 답변 끝 [mood: 코드]»를 한 번에 시킨다.
	// 끝 태그는 예전부터 초상 전환이 실측 동작하므로 별도 전달 장치가 필요 없다.
	internal bool GroupMoodTone;

	// 도구 호출 지시문(0.53.8) — 클라이언트가 tools를 실제로 보내는 상태일 때만 프롬프트에 절을 넣는다.
	internal bool Tools;

	// [필수 HOOK]+[사용자 지침]+[장기 기억](0.59.0) — 설정 MemoryEnabled일 때만 주입. MemoryStore(로컬 폴더)가 재원을 공급한다.
	internal bool MemoryOn;

	internal string MemoryGuidelines = string.Empty;

	internal string MemoryFacts = string.Empty;

	// [소설 형식 + 배경 설명] 주입 텍스트(0.59.1) — ChatPlugin.NovelText()가 만들어 양 경로(BuildSystem·Send)가 채운다.
	internal string NovelBlock = string.Empty;
}
