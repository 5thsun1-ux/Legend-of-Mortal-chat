using System;
using System.Collections.Generic;
using Microsoft.Win32;
using UnityEngine;

namespace LOMChat;

// LOMAssistant의 PanelTheme/StoryReviewPanel.AiStyles를 독립 모드에 맞게 옮긴 것.
// 따뜻한 종이가격 + 주홍(cinnabar) 포인트, 말풍선 채팅. 색값은 원모드의 명암两套 그대로다.
// Theme.Scale(기본 3배, cfg General.FontScale): 글자·여백·버튼 크기를 커피모드 S()처럼 함께 키운다.
internal static class Theme
{
	internal static float Scale = 3f;

	private static float _builtScale = -1f;

	internal static float S(float v)
	{
		return v * Scale;
	}

	internal static int Si(float v)
	{
		return Mathf.RoundToInt(v * Scale);
	}

	private static bool? _dark;

	internal static bool Dark
	{
		get
		{
			if (!_dark.HasValue)
			{
				try
				{
					_dark = Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "AppsUseLightTheme", 1) is int num && num == 0;
				}
				catch
				{
					_dark = false;
				}
			}
			return _dark.Value;
		}
	}

	internal static Color Paper => Dark ? new Color(0.13f, 0.12f, 0.11f) : new Color(0.95f, 0.92f, 0.85f);

	internal static Color PaperDeep => Dark ? new Color(0.24f, 0.21f, 0.18f) : new Color(0.9f, 0.86f, 0.77f);

	internal static Color PaperLight => Dark ? new Color(0.17f, 0.155f, 0.14f) : new Color(0.98f, 0.96f, 0.91f);

	internal static Color Ink => Dark ? new Color(0.9f, 0.86f, 0.79f) : new Color(0.17f, 0.14f, 0.11f);

	internal static Color InkMuted => Dark ? new Color(0.66f, 0.61f, 0.54f) : new Color(0.45f, 0.39f, 0.33f);

	internal static Color Edge => Dark ? new Color(0.46f, 0.39f, 0.31f) : new Color(0.55f, 0.45f, 0.33f);

	internal static Color Cinnabar => Dark ? new Color(0.76f, 0.24f, 0.19f) : new Color(0.7f, 0.17f, 0.13f);

	internal static Color OnCinnabar => new Color(0.97f, 0.93f, 0.88f);

	// ---- 텍스처 ----------------------------------------------------------

	private static readonly Dictionary<long, Texture2D> _solid = new Dictionary<long, Texture2D>();

	internal static Texture2D Solid(Color c)
	{
		long key = ((long)(int)(c.r * 255f) << 40) | ((long)(int)(c.g * 255f) << 32) | ((long)(int)(c.b * 255f) << 24) | (int)(c.a * 255f);
		if (_solid.TryGetValue(key, out var t) && t)
		{
			return t;
		}
		t = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
		t.SetPixel(0, 0, c);
		t.Apply();
		t.hideFlags = HideFlags.DontUnloadUnusedAsset;
		_solid[key] = t;
		return t;
	}

	// 바깥 2px 테두리 + 안쪽 채움 — 원모드의 Framed/Faded 말풍선 단순판. border는 (2,2,2,2).
	internal static Texture2D Framed(Color fill, Color edge)
	{
		long key = unchecked((((long)(int)(fill.r * 63f) << 42) | ((long)(int)(fill.g * 63f) << 36) | ((long)(int)(fill.b * 63f) << 30) | ((long)(int)(fill.a * 63f) << 24))
			| (((long)(int)(edge.r * 63f) << 18) | ((long)(int)(edge.g * 63f) << 12) | ((long)(int)(edge.b * 63f) << 6) | (int)(edge.a * 63f)));
		if (_solid.TryGetValue(key, out var t) && t)
		{
			return t;
		}
		t = new Texture2D(8, 8, TextureFormat.RGBA32, mipChain: false);
		Color inner = fill;
		for (int y = 0; y < 8; y++)
		{
			for (int x = 0; x < 8; x++)
			{
				int d = Math.Min(Math.Min(x, y), Math.Min(7 - x, 7 - y));
				Color c2;
				if (d >= 2)
				{
					c2 = inner;
				}
				else if (d == 1)
				{
					c2 = Color.Lerp(inner, edge, 0.55f);
				}
				else
				{
					c2 = new Color(edge.r, edge.g, edge.b, edge.a * 0.9f);
				}
				t.SetPixel(x, y, c2);
			}
		}
		t.Apply();
		t.hideFlags = HideFlags.DontUnloadUnusedAsset;
		_solid[key] = t;
		return t;
	}

	// ---- 스타일 ----------------------------------------------------------

	internal static GUISkin Skin;

	internal static GUIStyle BubbleUser;

	internal static GUIStyle BubbleBot;

	internal static GUIStyle Name;

	internal static GUIStyle Muted;

	internal static GUIStyle Primary;

	internal static GUIStyle SegOn;

	internal static GUIStyle SegOff;

	internal static GUIStyle Error;

	internal static GUIStyle NamePlate;

	private static GUIStyle _measureUser;

	private static GUIStyle _measureBot;

	private static void ScaleFont(GUIStyle g)
	{
		int num = ((g.fontSize > 0) ? g.fontSize : 12);
		g.fontSize = Mathf.Max(4, Mathf.RoundToInt(num * Scale));
	}

	internal static void Ensure()
	{
		if (Skin != null && Mathf.Approximately(_builtScale, Scale))
		{
			return;
		}
		GUISkin s = UnityEngine.Object.Instantiate(GUI.skin);
		s.hideFlags = HideFlags.DontUnloadUnusedAsset;

		ScaleFont(s.window);
		ScaleFont(s.label);
		ScaleFont(s.button);
		ScaleFont(s.toggle);
		ScaleFont(s.textField);
		ScaleFont(s.textArea);
		ScaleFont(s.box);

		s.window.normal.background = Solid(Paper);
		s.window.border = new RectOffset(0, 0, 0, 0);
		s.window.onNormal.textColor = Ink;
		s.window.fontStyle = FontStyle.Bold;
		s.window.padding = new RectOffset(Si(6f), Si(6f), Si(22f), Si(4f));

		s.label.normal.textColor = Ink;
		s.label.onNormal.textColor = Ink;

		s.button.normal.background = Framed(PaperLight, new Color(Edge.r, Edge.g, Edge.b, 0.75f));
		s.button.hover.background = Framed(PaperDeep, Cinnabar);
		s.button.active.background = Framed(PaperDeep, Cinnabar);
		s.button.border = new RectOffset(2, 2, 2, 2);
		s.button.normal.textColor = Ink;
		s.button.hover.textColor = Ink;
		s.button.active.textColor = Ink;

		s.toggle.normal.textColor = Ink;
		s.toggle.onNormal.textColor = Ink;

		s.textField.normal.background = Framed(PaperLight, new Color(Edge.r, Edge.g, Edge.b, 0.6f));
		s.textField.border = new RectOffset(2, 2, 2, 2);
		s.textField.normal.textColor = Ink;
		s.textArea.normal.background = Framed(PaperLight, new Color(Edge.r, Edge.g, Edge.b, 0.6f));
		s.textArea.border = new RectOffset(2, 2, 2, 2);
		s.textArea.normal.textColor = Ink;

		s.box.normal.background = Framed(new Color(Paper.r, Paper.g, Paper.b, 0.98f), new Color(Edge.r, Edge.g, Edge.b, 0.45f));
		s.box.border = new RectOffset(2, 2, 2, 2);

		s.settings.cursorColor = Ink;
		s.settings.selectionColor = new Color(Cinnabar.r, Cinnabar.g, Cinnabar.b, 0.45f);

		BubbleUser = MakeBubble(s.label, PaperDeep, new Color(Edge.r, Edge.g, Edge.b, 0.6f));
		BubbleBot = MakeBubble(s.label, PaperLight, new Color(Edge.r, Edge.g, Edge.b, 0.4f));

		Name = new GUIStyle(s.label);
		Name.fontStyle = FontStyle.Bold;
		Name.normal.textColor = Cinnabar;
		Name.margin = new RectOffset(Si(4f), 0, Si(8f), 0);

		Muted = new GUIStyle(s.label);
		Muted.normal.textColor = InkMuted;
		Muted.wordWrap = true;

		Error = new GUIStyle(s.label);
		Error.normal.textColor = new Color(0.72f, 0.22f, 0.18f);
		Error.wordWrap = true;

		NamePlate = new GUIStyle(s.label);
		NamePlate.alignment = TextAnchor.MiddleCenter;
		NamePlate.fontStyle = FontStyle.Bold;
		NamePlate.normal.textColor = OnCinnabar;
		NamePlate.onNormal.textColor = OnCinnabar;
		NamePlate.normal.background = Solid(Cinnabar);
		NamePlate.padding = new RectOffset(Si(6f), Si(6f), Si(6f), Si(4f));

		Primary = new GUIStyle(s.button);
		Primary.normal.background = Framed(Cinnabar, new Color(Cinnabar.r * 0.6f, Cinnabar.g * 0.6f, Cinnabar.b * 0.6f, 1f));
		Primary.hover.background = Primary.normal.background;
		Primary.active.background = Framed(new Color(Mathf.Clamp01(Cinnabar.r + 0.08f), Cinnabar.g, Cinnabar.b, 1f), new Color(Cinnabar.r * 0.6f, Cinnabar.g * 0.6f, Cinnabar.b * 0.6f, 1f));
		Primary.normal.textColor = OnCinnabar;
		Primary.hover.textColor = OnCinnabar;
		Primary.active.textColor = OnCinnabar;
		Primary.fontStyle = FontStyle.Bold;

		SegOn = new GUIStyle(s.button);
		SegOn.normal.background = Framed(PaperDeep, Cinnabar);
		SegOn.hover.background = SegOn.normal.background;
		SegOn.active.background = SegOn.normal.background;
		SegOn.normal.textColor = Ink;
		SegOn.fontStyle = FontStyle.Bold;

		SegOff = new GUIStyle(s.button);
		SegOff.normal.background = Framed(PaperLight, new Color(Edge.r, Edge.g, Edge.b, 0.45f));
		SegOff.hover.background = Framed(PaperDeep, new Color(Edge.r, Edge.g, Edge.b, 0.7f));
		SegOff.active.background = Framed(PaperDeep, Cinnabar);
		SegOff.normal.textColor = InkMuted;

		_measureUser = new GUIStyle(BubbleUser)
		{
			wordWrap = false
		};
		_measureBot = new GUIStyle(BubbleBot)
		{
			wordWrap = false
		};
		Skin = s;
		_builtScale = Scale;
	}

	// 확대된 s.label 기준이어야 말풍선 글씨도 배율을 따른다 (GUI.skin.label 은 원본 1배 그대로).
	private static GUIStyle MakeBubble(GUIStyle baseLabel, Color fill, Color edge)
	{
		GUIStyle g = new GUIStyle(baseLabel);
		g.wordWrap = true;
		g.normal.textColor = Ink;
		g.normal.background = Framed(fill, edge);
		g.border = new RectOffset(2, 2, 2, 2);
		g.padding = new RectOffset(Si(14f), Si(14f), Si(10f), Si(10f));
		g.margin = new RectOffset(0, 0, Si(6f), Si(6f));
		return g;
	}

	// 말풍선 폭: 원모드 BubbleWidth의 단순판 — 한 줄로 뻗는 폭을 재서 최대폭 안에 자른다.
	internal static float BubbleWidth(string text, GUIStyle style, bool user, float max)
	{
		if (string.IsNullOrEmpty(text))
		{
			return 0f;
		}
		GUIStyle m = user ? _measureUser : _measureBot;
		float w = m.CalcSize(new GUIContent(text)).x + (float)style.padding.horizontal + S(6f);
		if (w > max)
		{
			w = max;
		}
		if (w < S(80f))
		{
			w = S(80f);
		}
		return w;
	}
}
