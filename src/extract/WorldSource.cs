using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class WorldSource
{
	internal readonly List<string[]> Index = new List<string[]>();

	internal readonly List<string[]> Fields = new List<string[]>();

	internal readonly List<string[]> Texts = new List<string[]>();

	internal readonly List<string[]> TypeRows = new List<string[]>();

	internal readonly List<string> Diag = new List<string>();

	private const int MaxFieldsPerObject = 80;

	private const int MaxArrayItems = 40;

	private const int MaxValueChars = 4000;

	private const int MaxFieldRows = 400000;

	private Dictionary<string, List<string>> _tail;

	private Dictionary<string, string> _bodies;

	private int _objects;

	internal IEnumerator Read(IExtractHost host, string outDir, Dictionary<string, string> texts)
	{
		_tail = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		_bodies = texts;
		int keyCount = 0;
		if (texts != null)
		{
			foreach (KeyValuePair<string, string> text3 in texts)
			{
				if (string.IsNullOrEmpty(text3.Key))
				{
					continue;
				}
				keyCount++;
				int num = text3.Key.LastIndexOf('/');
				string text = ((num < 0) ? text3.Key : text3.Key.Substring(num + 1));
				if (text.Length == 0)
				{
					continue;
				}
				Index1(text, text3.Key);
				if (text.IndexOf('_') < 0 || text.Length > 96)
				{
					continue;
				}
				string[] array = text.Split('_');
				if (array.Length < 2 || array.Length > 10)
				{
					continue;
				}
				string text2 = string.Empty;
				for (int num2 = array.Length - 1; num2 >= 1; num2--)
				{
					text2 = ((text2.Length != 0) ? (array[num2] + "_" + text2) : array[num2]);
					if (text2.Length >= 4)
					{
						Index1(text2, text3.Key);
					}
				}
				text2 = string.Empty;
				for (int i = 0; i < array.Length - 1; i++)
				{
					text2 = ((text2.Length != 0) ? (text2 + "_" + array[i]) : array[i]);
					if (text2.Length >= 4)
					{
						Index1(text2, text3.Key);
					}
				}
			}
		}
		Diag.Add("Lean 이름 색인 " + _tail.Count + "개 (문구 " + keyCount + "개에서)");
		Object[] objs = null;
		try
		{
			objs = GameBridge.FindObjectsAll(typeof(ScriptableObject));
		}
		catch (Exception ex)
		{
			GameBridge.Fail("월드 오브젝트 수집", ex);
		}
		if (objs == null)
		{
			Diag.Add("ScriptableObject 를 못 찾음");
			yield break;
		}
		Diag.Add("로드된 ScriptableObject " + objs.Length + "개");
		Pack.Dir(outDir, "world");
		Dictionary<string, int> countByType = new Dictionary<string, int>(StringComparer.Ordinal);
		Dictionary<string, int> textByType = new Dictionary<string, int>(StringComparer.Ordinal);
		int skipped = 0;
		for (int j = 0; j < objs.Length; j++)
		{
			Object o = objs[j];
			if (o == (Object)null)
			{
				continue;
			}
			if (!IsGameType(((object)o).GetType()))
			{
				skipped++;
				continue;
			}
			try
			{
				DumpOne(o, countByType, textByType);
			}
			catch (Exception ex2)
			{
				GameBridge.Fail("월드 덤프 " + o.name, ex2);
			}
			if (j % 100 == 0)
			{
				host.SetProgress("월드 " + j + "/" + objs.Length);
				yield return null;
			}
			if (Fields.Count > 400000)
			{
				Diag.Add("필드 상한(" + 400000 + ") 도달 — 나머지 생략");
				break;
			}
		}
		_objects = Index.Count;
		int matched = 0;
		for (int k = 0; k < Index.Count; k++)
		{
			if (Index[k][3] != "0")
			{
				matched++;
			}
		}
		Diag.Add("월드 개체 " + _objects + "개 · 필드 " + Fields.Count + "행 · 연결 문구 " + Texts.Count + "개 · 문구 붙은 개체 " + matched + "/" + _objects + " · 제외(Unity 타입) " + skipped + "개");
		List<KeyValuePair<string, int>> rows = new List<KeyValuePair<string, int>>(countByType);
		rows.Sort((KeyValuePair<string, int> a, KeyValuePair<string, int> b) => b.Value.CompareTo(a.Value));
		for (int num3 = 0; num3 < rows.Count; num3++)
		{
			textByType.TryGetValue(rows[num3].Key, out var value);
			TypeRows.Add(new string[3]
			{
				rows[num3].Key,
				rows[num3].Value.ToString(),
				value.ToString()
			});
		}
		Pack.WriteRows(Path.Combine(outDir, "world", "index.tsv"), Index, "타입\t이름\t필드수\t연결 문구수");
		Pack.WriteRows(Path.Combine(outDir, "world", "fields.tsv"), Fields, "타입\t이름\t필드\t값");
		Pack.WriteRows(Path.Combine(outDir, "world", "text.tsv"), Texts, "타입\t이름\tLean키\t본문");
		Pack.WriteRows(Path.Combine(outDir, "world", "types.tsv"), TypeRows, "타입\t개체수\t연결 문구수");
		yield return null;
	}

	private void Index1(string name, string key)
	{
		if (name.Length >= 2)
		{
			if (!_tail.TryGetValue(name, out var value))
			{
				value = new List<string>();
				_tail[name] = value;
			}
			if (value.Count < 60)
			{
				value.Add(key);
			}
		}
	}

	private static bool IsGameType(Type t)
	{
		string text = t.Namespace ?? string.Empty;
		if (text.StartsWith("UnityEngine", StringComparison.Ordinal))
		{
			return false;
		}
		if (text.StartsWith("UnityEditor", StringComparison.Ordinal))
		{
			return false;
		}
		if (text.StartsWith("TMPro", StringComparison.Ordinal))
		{
			return false;
		}
		if (text.StartsWith("Unity", StringComparison.Ordinal))
		{
			return false;
		}
		return true;
	}

	private void DumpOne(Object o, Dictionary<string, int> countByType, Dictionary<string, int> textByType)
	{
		Type type = ((object)o).GetType();
		string name = type.Name;
		string text = o.name ?? string.Empty;
		countByType.TryGetValue(name, out var value);
		countByType[name] = value + 1;
		List<string> list = new List<string>();
		int num = 0;
		for (Type type2 = type; type2 != null && type2 != typeof(object) && type2 != typeof(Object) && num < 80; type2 = type2.BaseType)
		{
			FieldInfo[] fields;
			try
			{
				fields = type2.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			}
			catch
			{
				continue;
			}
			for (int i = 0; i < fields.Length; i++)
			{
				if (num >= 80)
				{
					break;
				}
				FieldInfo fieldInfo = fields[i];
				if (fieldInfo == null || fieldInfo.IsStatic)
				{
					continue;
				}
				string name2 = fieldInfo.Name;
				if (name2.Length == 0 || name2[0] == '<' || fieldInfo.FieldType.IsPointer)
				{
					continue;
				}
				string text2;
				try
				{
					text2 = Render(fieldInfo.GetValue(o), 0);
				}
				catch (Exception)
				{
					text2 = "(읽기 실패)";
				}
				Fields.Add(new string[4] { name, text, name2, text2 });
				num++;
				object obj2 = null;
				try
				{
					obj2 = fieldInfo.GetValue(o);
				}
				catch
				{
				}
				if (obj2 is string text3 && list.Count < 16)
				{
					string text4 = text3.Trim();
					if (text4.Length >= 2 && text4.Length <= 80 && list.IndexOf(text4) < 0)
					{
						list.Add(text4);
					}
				}
			}
		}
		int num2 = 0;
		if (text.Length > 0 && _tail != null)
		{
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			if (text.Length >= 2 && list.IndexOf(text) < 0)
			{
				list.Insert(0, text);
			}
			for (int j = 0; j < list.Count; j++)
			{
				if (!_tail.TryGetValue(list[j], out var value2) || value2.Count == 0)
				{
					continue;
				}
				for (int k = 0; k < value2.Count && k < 60; k++)
				{
					string text5 = value2[k];
					if (hashSet.Add(text5))
					{
						string value3 = null;
						if (_bodies != null)
						{
							_bodies.TryGetValue(text5, out value3);
						}
						Texts.Add(new string[4]
						{
							name,
							text,
							text5,
							value3 ?? string.Empty
						});
						num2++;
						if (num2 >= 120)
						{
							break;
						}
					}
				}
				if (num2 >= 120)
				{
					break;
				}
			}
		}
		textByType.TryGetValue(name, out var value4);
		textByType[name] = value4 + num2;
		Index.Add(new string[4]
		{
			name,
			text,
			num.ToString(),
			num2.ToString()
		});
	}

	private static string Render(object v, int depth)
	{
		if (v == null)
		{
			return string.Empty;
		}
		if (depth > 2)
		{
			return "…";
		}
		Type type = v.GetType();
		if (v is string)
		{
			return Cut((string)v);
		}
		if (type.IsPrimitive)
		{
			return v.ToString();
		}
		if (type.IsEnum)
		{
			return v.ToString();
		}
		Object val = (Object)((v is Object) ? v : null);
		if (val != (Object)null)
		{
			string text = string.Empty;
			try
			{
				text = val.name;
			}
			catch
			{
			}
			return "[" + type.Name + "] " + text;
		}
		if (v is IEnumerable enumerable)
		{
			StringBuilder stringBuilder = new StringBuilder();
			int num = 0;
			int num2 = 0;
			foreach (object item in enumerable)
			{
				num2++;
				if (num < 40)
				{
					if (num > 0)
					{
						stringBuilder.Append(" | ");
					}
					stringBuilder.Append(Render(item, depth + 1));
					num++;
				}
			}
			if (num2 > num)
			{
				stringBuilder.Append(" …(+" + (num2 - num) + ")");
			}
			return Cut(stringBuilder.ToString());
		}
		StringBuilder stringBuilder2 = new StringBuilder();
		FieldInfo[] fields;
		try
		{
			fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		}
		catch
		{
			return Cut(v.ToString());
		}
		int num3 = 0;
		for (int i = 0; i < fields.Length; i++)
		{
			if (num3 >= 12)
			{
				break;
			}
			if (fields[i].IsStatic)
			{
				continue;
			}
			string name = fields[i].Name;
			if (name.Length != 0 && name[0] != '<')
			{
				string value;
				try
				{
					value = Render(fields[i].GetValue(v), depth + 1);
				}
				catch
				{
					value = "?";
				}
				if (stringBuilder2.Length > 0)
				{
					stringBuilder2.Append(", ");
				}
				stringBuilder2.Append(name).Append('=').Append(value);
				num3++;
			}
		}
		if (stringBuilder2.Length == 0)
		{
			return Cut(v.ToString());
		}
		return Cut("{" + stringBuilder2.ToString() + "}");
	}

	private static string Cut(string s)
	{
		if (s == null)
		{
			return string.Empty;
		}
		s = s.Replace("\r", " ").Replace("\n", " ");
		if (s.Length <= 4000)
		{
			return s;
		}
		return s.Substring(0, 4000) + "…";
	}
}
