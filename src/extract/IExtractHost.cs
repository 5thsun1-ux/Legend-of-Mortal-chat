namespace LOMExtract;

// 추출기가 호스트(ChatPlugin이 구현)를 불러오는 통로 — 원래 LOMExtract 단독 플러그인의 ExtractPlugin을 직접 받던 것을
// LOMChat 내부 흡수(0.53.6)에 맞게 인터페이스로 바꾼 것. 진행 상황 한 줄과 완료 통보만 넘긴다.
internal interface IExtractHost
{
	void SetProgress(string text);

	void FinishExtract(string root, string coverage, string summary);
}
