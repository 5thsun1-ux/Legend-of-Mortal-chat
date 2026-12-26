namespace LOMChat;

internal sealed class ChatMsg
{
	internal string Role;

	internal string Content;

	// 도구 호출(0.53.8) — assistant 메시지의 원본 tool_calls 배열 JSON(직렬화용,SendWithTools만 사용).
	internal string ToolCallsJson;

	// role == "tool" 메시지: 어떤 호출에 대한 결과인지 가리키는 id.
	internal string ToolCallId;

	internal ChatMsg(string role, string content)
	{
		Role = role;
		Content = content;
	}
}
