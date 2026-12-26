using System.Collections.Generic;

namespace LOMChat;

internal sealed class PersonaCard
{
	internal string Id = string.Empty;

	internal string Name = string.Empty;

	internal string Title = string.Empty;

	internal string EnumName = string.Empty;

	// persona json의 "member" — RelationshipStatType 열거 멤버 이름(한자, 예: 小師妹). 인물 호감도 값을 세이브에서 찾을 때 쓴다.
	internal string MemberName = string.Empty;

	internal List<string> Intro = new List<string>();

	internal int PortraitCount;

	internal int LineCount;

	internal string Label => (!string.IsNullOrEmpty(Name)) ? (Name + " (" + Id + ")") : Id;
}
