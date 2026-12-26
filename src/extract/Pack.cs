using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMExtract;

internal static class Pack
{
	internal static string Ext = ".txt";

	internal static string FixPath(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return path;
		}
		if (Ext == ".tsv")
		{
			return path;
		}
		if (path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
		{
			return Path.ChangeExtension(path, Ext);
		}
		return path;
	}

	internal static string Dir(string root, string sub)
	{
		string text = Path.Combine(root, sub);
		try
		{
			Directory.CreateDirectory(text);
		}
		catch
		{
		}
		return text;
	}

	internal static void WriteText(string path, string text)
	{
		path = FixPath(path);
		try
		{
			string directoryName = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch (Exception ex)
		{
			GameBridge.Fail("WriteText " + path, ex);
		}
	}

	internal static void WriteTsv(string path, IEnumerable<KeyValuePair<string, string>> rows, string header = null)
	{
		StringBuilder stringBuilder = new StringBuilder();
		bool flag = Ext == ".md";
		OpenBlock(stringBuilder, path, header, flag);
		foreach (KeyValuePair<string, string> row in rows)
		{
			stringBuilder.Append(Esc(row.Key)).Append('\t').Append(Esc(row.Value))
				.Append('\n');
		}
		if (flag)
		{
			stringBuilder.Append("~~~\n");
		}
		WriteText(path, stringBuilder.ToString());
	}

	internal static void WriteRows(string path, IEnumerable<string[]> rows, string header = null)
	{
		StringBuilder stringBuilder = new StringBuilder();
		bool flag = Ext == ".md";
		OpenBlock(stringBuilder, path, header, flag);
		foreach (string[] row in rows)
		{
			for (int i = 0; i < row.Length; i++)
			{
				if (i > 0)
				{
					stringBuilder.Append('\t');
				}
				stringBuilder.Append(Esc(row[i]));
			}
			stringBuilder.Append('\n');
		}
		if (flag)
		{
			stringBuilder.Append("~~~\n");
		}
		WriteText(path, stringBuilder.ToString());
	}

	private static void OpenBlock(StringBuilder sb, string path, string header, bool md)
	{
		if (!md)
		{
			if (header != null && Ext != ".tsv")
			{
				sb.Append("# ").Append(header).Append('\n');
			}
			return;
		}
		sb.Append("# ").Append(Path.GetFileNameWithoutExtension(path)).Append("\n\n");
		if (header != null)
		{
			sb.Append("> 열: ").Append(header.Replace("\t", " · ")).Append(" (탭 구분)\n\n");
		}
		sb.Append("~~~\n");
	}

	internal static string Esc(string s)
	{
		if (s == null)
		{
			return string.Empty;
		}
		if (s.IndexOf('\\') < 0 && s.IndexOf('\t') < 0 && s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0)
		{
			return s;
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length + 8);
		foreach (char c in s)
		{
			switch (c)
			{
			case '\\':
				stringBuilder.Append("\\\\");
				break;
			case '\t':
				stringBuilder.Append("\\t");
				break;
			case '\n':
				stringBuilder.Append("\\n");
				break;
			case '\r':
				stringBuilder.Append("\\r");
				break;
			default:
				stringBuilder.Append(c);
				break;
			}
		}
		return stringBuilder.ToString();
	}

	internal static string Q(string s)
	{
		if (s == null)
		{
			return "null";
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length + 8);
		stringBuilder.Append('"');
		foreach (char c in s)
		{
			switch (c)
			{
			case '\n':
				stringBuilder.Append("\\n");
				continue;
			case '\r':
				stringBuilder.Append("\\r");
				continue;
			case '\t':
				stringBuilder.Append("\\t");
				continue;
			}
			if (c != '"')
			{
				if (c == '\\')
				{
					stringBuilder.Append("\\\\");
				}
				else if (c < ' ')
				{
					StringBuilder stringBuilder2 = stringBuilder.Append("\\u");
					int num = c;
					stringBuilder2.Append(num.ToString("x4"));
				}
				else
				{
					stringBuilder.Append(c);
				}
			}
			else
			{
				stringBuilder.Append("\\\"");
			}
		}
		stringBuilder.Append('"');
		return stringBuilder.ToString();
	}

	internal static string Hash(string s)
	{
		ulong num = 14695981039346656037uL;
		if (s != null)
		{
			for (int i = 0; i < s.Length; i++)
			{
				num ^= s[i];
				num *= 1099511628211L;
			}
		}
		return num.ToString("x16");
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
