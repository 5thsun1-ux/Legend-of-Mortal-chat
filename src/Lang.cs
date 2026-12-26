namespace LOMChat;

// 언어 설정(0.53.0 — 맨 윗줄 버튼으로 순환, config [General] Language에 저장).
//   0 = 한국어            → 팩에서 뽑은 현행 텍스트(story/·world/)와 게임 런타임 테이블(한글) 사용
//   1 = 중국 간체          → 같은 팩의 lean/lean_ChineseSimplified.txt
//   2 = 대만 정체          → 같은 팩의 lean/lean_ChineseTraditional.txt
//   3 = 일본어 모드        → JPMOD(https://dlaqe2334.github.io/LOM-JPMOD/)가 주입한 게임 런타임 언어 테이블.
//                            모드가 켜져 있으면 LocaleResolver가 일본어를 반환하므로 같은 소스를 읽는다(TextSource).
// 프롬프트 고정 지시문은 L10n.T(key), 게임 자료 본문은 TextSource.Get(key)로 해석한다 — 2-4 요구: 다른 언어가 섞이면 안 됨.
internal static class Lang
{
	internal const int Ko = 0;

	internal const int ZhCn = 1;

	internal const int ZhTw = 2;

	internal const int Ja = 3;

	// 현재 언어. ChatPlugin이 Awake와 버튼 클릭 때 맞춘다(모든 스레드에서 읽기만 함).
	internal static int Cur = Ko;

	internal static int Normalize(int v)
	{
		return (v >= Ko && v <= Ja) ? v : Ko;
	}

	// 버튼에 쓰는 각 언어의 자기 이름 — 어느 언어 UI에서도 똑같이 보인다.
	internal static string Label(int v)
	{
		switch (v)
		{
		case ZhCn:
			return "简体";
		case ZhTw:
			return "繁體";
		case Ja:
			return "日本語";
		default:
			return "한국어";
		}
	}

	// lean 테이블 파일명. ko는 팩 추출물(현행 파일)을 쓰므로 null, ja는 런타임 테이블이라 null.
	internal static string PackFile(int v)
	{
		switch (v)
		{
		case ZhCn:
			return "lean_ChineseSimplified.txt";
		case ZhTw:
			return "lean_ChineseTraditional.txt";
		default:
			return null;
		}
	}
}
