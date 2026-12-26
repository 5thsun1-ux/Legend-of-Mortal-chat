using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.LowLevel;

namespace LOMChat;

// 채팅 창이 열려 있는 동안 뒤의 게임이 «이번 프레임의 입력»을 못 읽게 만든다. (0.59.16 대대 보강)
// 겹 1) 레거시 입력: Unity 플레이어 루프의 EarlyUpdate(입력 장치에서 키·클릭 상태를 읽어오는 단계) 맨
//       마지막에 자체 펌프를 끼워 Input.ResetInputAxes()로 그 입력을 지운다 → Fungus 대화 진행·GetKey 폴링이 먹통이 된다.
// 겹 2) uGUI EventSystem: 창이 열린 동안 모든 EventSystem 컴포넌트를 끈다. 되살아난 것은 매 프레임 재차단하고,
//       장면 전환으로 새로 생긴 것을 잡아 0.5초마다 재탐색한다 → 세이브/로드/종료 메뉴의 클릭·Enter가 봉쇄된다.
// 겹 3) 새 Input System(Unity.InputSystem): 키보드·마우스 상태를 처리하는 «InputSystem.Update» 자체를
//       PlayerLoop에서 제거했다가 창을 닫으면 제자리에 되돌린다. 기존 방식(Device.Disable())은 타자가
//       들어올 때마다 OS 백엔드가 장치를 자동 재추가로 되살려 «타자마다 게임이 반응»했다(0.59.15까지의 유출).
//       루프 절단은 상태 갱신·액션 콜백을 원천에서 막으므로 되살아날 통로 자체가 없다. 루프에서 못 찾은
//       옛 구성이면 «매 프레임 재확인 disable»로 대치한다.
// IMGUI 채팅 창은 키·클릭을 Event.current(OS 이벤트 큐)로 직접 소비하므로 어떤 봉쇄의 영향도 없다.
// 창 열기/닫기 핫키(F8)도 OnGUI에서 Event 기준으로 판정 → 봉쇄 중에도 항상 살아 있다.
// (UnityEngine.Input 메서드를 직접 패치하는 하모니 방식은 icall 경계에서 불안정해 이 공식 API 방식을 쓴다.)
internal static class InputMute
{
	// 창이 열려 있는 동안 true. 매 프레임 루프 펌프가 확인하므로 volatile.
	internal static volatile bool Muted;

	// PlayerLoopSystem.updateDelegate — 필드는 public이지만 위임 타입이 내부 타입이라 리플렉션으로만 넣을 수 있다.
	private static readonly FieldInfo UpdateDelegateField = typeof(PlayerLoopSystem).GetField("updateDelegate");

	// 부팅 시(Awake) 한 번. 실패해도 대화 기능에는 영향 없고 봉쇄만 꺼진다.
	internal static string Install()
	{
		try
		{
			if (UpdateDelegateField == null)
			{
				return "이 Unity 버전에서는 사용 불가(updateDelegate 필드 없음)";
			}
			PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
			PlayerLoopSystem[] top = root.subSystemList;
			if (top == null || top.Length == 0)
			{
				return "플레이어 루프 구조를 읽지 못함";
			}
			// 최상위 단계 중 EarlyUpdate 찾기(입력 폴링이 이 안에서 끝난다)
			int idx = -1;
			for (int i = 0; i < top.Length; i++)
			{
				if (top[i].type != null && top[i].type.FullName == "UnityEngine.PlayerLoop.EarlyUpdate")
				{
					idx = i;
					break;
				}
			}
			if (idx < 0)
			{
				return "EarlyUpdate 단계를 찾지 못함";
			}
			List<PlayerLoopSystem> subs = new List<PlayerLoopSystem>();
			if (top[idx].subSystemList != null)
			{
				subs.AddRange(top[idx].subSystemList);
			}
			for (int i = 0; i < subs.Count; i++)
			{
				if (subs[i].type == typeof(InputMute))
				{
					return "이미 설치됨"; // 이중 설치 방지
				}
			}
			// 자체 시스템 추가 — EarlyUpdate의 «마지막»이라 입력이 전부 채워진 직후에 지운다.
			PlayerLoopSystem pump = new PlayerLoopSystem();
			pump.type = typeof(InputMute);
			object boxed = pump; // 구조체를 박싱해 private 위임 타입 필드를 리플렉션으로 채운다
			Delegate handler = Delegate.CreateDelegate(UpdateDelegateField.FieldType,
				typeof(InputMute).GetMethod(nameof(Pump), BindingFlags.Static | BindingFlags.NonPublic));
			UpdateDelegateField.SetValue(boxed, handler);
			subs.Add((PlayerLoopSystem)boxed);
			top[idx].subSystemList = subs.ToArray();
			PlayerLoop.SetPlayerLoop(root);
			return "입력 봉쇄 3겹: EarlyUpdate 레거시 소거(" + (subs.Count - 1) + "단계 뒤) · EventSystem=" + ((EventSystemType != null) ? "o" : "-") + " · 새InputSystem=" + ((InputSystemType != null) ? "루프절단 준비" : "-");
		}
		catch (Exception ex)
		{
			return "설치 실패: " + ex.Message;
		}
	}

	// 매 프레임 EarlyUpdate 종료 직전에 불린다. 창이 닫혀 있으면 아무 일도 하지 않는다.
	private static void Pump()
	{
		if (Muted)
		{
			Input.ResetInputAxes();
			BlockInputSystemUpdate(); // 전이 때 1회 — PlayerLoop에서 InputSystem.Update 제거
			if (!_loopCut)
			{
				MuteFallbackDevices(true); // 루프에서 못 찾은 옛 구성 — 매 프레임 재확인 disable
			}
			MuteEventSystems(true);
			return;
		}
		if (_loopCut)
		{
			RestoreInputSystemUpdate();
		}
		if (_fallbackKbd != null || _fallbackMouse != null)
		{
			MuteFallbackDevices(false);
		}
		if (_disabledEventSystems.Count > 0)
		{
			MuteEventSystems(false);
		}
	}

	// ── 봉쇄 겹 3: 새 Input System의 Update를 PlayerLoop에서 절단(0.59.16) ──
	// Unity.InputSystem.dll의 «InputSystem.Update» 서브시스템(장치는 살아있되 상태 갱신·액션 발동만 멈춤)을
	// 제거한다. 제거 위치(최상위 단계 인덱스 + 제거 후 기준 삽입 인덱스)를 기억했다가 창을 닫으면 되돌린다.
	private class Removed
	{
		public int Top;

		public List<int> At = new List<int>();

		public List<PlayerLoopSystem> Sys = new List<PlayerLoopSystem>();
	}

	private static readonly List<Removed> _removed = new List<Removed>();

	private static bool _loopCut;

	private static bool IsInputSystemUpdate(PlayerLoopSystem s)
	{
		if (s.type == null)
		{
			return false;
		}
		string n = s.type.FullName;
		if (n == null)
		{
			return false;
		}
		return n.StartsWith("UnityEngine.InputSystem") || n.Contains("InputUpdate") || n.Contains("InputProcess");
	}

	private static void BlockInputSystemUpdate()
	{
		if (_loopCut || _cutTried)
		{
			return; // 봉쇄 진입 시 1회만 시도 — 실패 시(옛 구성)에는 매 프레임 재스캔 안 함
		}
		_cutTried = true;
		try
		{
			PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
			PlayerLoopSystem[] top = root.subSystemList;
			if (top == null)
			{
				return;
			}
			bool any = false;
			for (int t = 0; t < top.Length; t++)
			{
				PlayerLoopSystem[] subs = top[t].subSystemList;
				if (subs == null)
				{
					continue;
				}
				Removed r = null;
				List<PlayerLoopSystem> keep = new List<PlayerLoopSystem>();
				for (int s = 0; s < subs.Length; s++)
				{
					if (IsInputSystemUpdate(subs[s]))
					{
						if (r == null)
						{
							r = new Removed();
							r.Top = t;
						}
						r.At.Add(keep.Count); // «제거 후» 목록에서 원래 있어야 할 자리 — 복원 시 오름차순 재삽입으로 순서 보존
						r.Sys.Add(subs[s]);
						any = true;
					}
					else
					{
						keep.Add(subs[s]);
					}
				}
				if (r != null)
				{
					_removed.Add(r);
					PlayerLoopSystem st = top[t];
					st.subSystemList = keep.ToArray();
					top[t] = st;
				}
			}
			if (any)
			{
				PlayerLoop.SetPlayerLoop(root);
				_loopCut = true;
				if (!_cutLogged)
				{
					_cutLogged = true;
					int n = 0;
					for (int r = 0; r < _removed.Count; r++)
					{
						n += _removed[r].Sys.Count;
					}
					Debug.Log((object)("[LOMChat] 입력 봉쇄: 새 InputSystem 루프 절단 " + n + "곳 (창 닫으면 복원)"));
				}
			}
			else if (InputSystemType != null && !_fbLogged)
			{
				_fbLogged = true;
				Debug.Log((object)"[LOMChat] 입력 봉쇄: 루프에서 InputSystem.Update 미발견 → 매 프레임 장치끄기 대치 사용");
			}
		}
		catch
		{
		}
	}

	private static bool _cutLogged;

	private static bool _fbLogged;

	private static void RestoreInputSystemUpdate()
	{
		try
		{
			PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
			PlayerLoopSystem[] top = root.subSystemList;
			if (top != null)
			{
				for (int r = 0; r < _removed.Count; r++)
				{
					Removed rem = _removed[r];
					if (rem.Top >= top.Length)
					{
						continue;
					}
					PlayerLoopSystem st = top[rem.Top];
					List<PlayerLoopSystem> subs = (st.subSystemList != null) ? new List<PlayerLoopSystem>(st.subSystemList) : new List<PlayerLoopSystem>();
					for (int i = 0; i < rem.Sys.Count; i++)
					{
						int at = rem.At[i];
						if (at < 0)
						{
							at = 0;
						}
						if (at > subs.Count)
						{
							at = subs.Count;
						}
						subs.Insert(at, rem.Sys[i]);
					}
					st.subSystemList = subs.ToArray();
					top[rem.Top] = st;
				}
				PlayerLoop.SetPlayerLoop(root);
			}
		}
		catch
		{
		}
		_removed.Clear();
		_loopCut = false;
		_cutTried = false;
	}

	private static bool _cutTried;

	// 루프 절단이 안 되는 옛 InputSystem 구성용 대치책. Device.Disable()은 OS 입력으로 장치가 되살아나므로
	// «끄기»는 매 프레임 확인(되살아나면 그 직후 다시 차단)한다. 창을 닫으면 기억해 둔 장치를 Enable로 복원.
	private static readonly Type InputSystemType = Type.GetType("UnityEngine.InputSystem.InputSystem, Unity.InputSystem");

	private static object _fallbackKbd;

	private static object _fallbackMouse;

	private static void MuteFallbackDevices(bool on)
	{
		try
		{
			if (InputSystemType == null)
			{
				return;
			}
			if (on)
			{
				object kbd = GetInputSystemDevice("keyboard");
				if (kbd != null && DeviceEnabled(kbd))
				{
					InvokeVoid(kbd, "Disable");
					_fallbackKbd = kbd;
				}
				object mouse = GetInputSystemDevice("mouse");
				if (mouse != null && DeviceEnabled(mouse))
				{
					InvokeVoid(mouse, "Disable");
					_fallbackMouse = mouse;
				}
			}
			else
			{
				if (_fallbackKbd != null)
				{
					InvokeVoid(_fallbackKbd, "Enable");
					_fallbackKbd = null;
				}
				if (_fallbackMouse != null)
				{
					InvokeVoid(_fallbackMouse, "Enable");
					_fallbackMouse = null;
				}
			}
		}
		catch
		{
		}
	}

	private static object GetInputSystemDevice(string propertyName)
	{
		PropertyInfo p = InputSystemType.GetProperty(propertyName, BindingFlags.Static | BindingFlags.Public);
		return (p != null) ? p.GetValue(null, null) : null;
	}

	private static bool DeviceEnabled(object device)
	{
		PropertyInfo p = device.GetType().GetProperty("enabled", BindingFlags.Instance | BindingFlags.Public);
		return (p == null) || (bool)p.GetValue(device, null);
	}

	private static void InvokeVoid(object target, string methodName)
	{
		MethodInfo m = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public);
		if (m != null)
		{
			m.Invoke(target, null);
		}
	}

	// ── 봉쇄 겹 2: uGUI EventSystem 끄기 ──
	// 레거시 입력 상태를 지워도 EventSystem이 캐치한 클릭·포커스(선택된 버튼의 Enter/Space 발동)는 남는다.
	// 창이 열린 동안만 모든 EventSystem 컴포넌트를 비활성화하고, 창을 닫으면 그 때 우리가 끈 것만 되돌린다.
	// 0.59.16 — 누군가 다시 켜면 매 프레임 재차단, 장면 전환으로 «새로» 생긴 것은 0.5초마다 재탐색.
	// (타입은 리플렉션으로 찾는다 — 참조 어셈블리 추가 없이 동작.)
	private static readonly List<Behaviour> _disabledEventSystems = new List<Behaviour>();

	private static readonly Type EventSystemType = Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI");

	private static int _esTick;

	private static void MuteEventSystems(bool on)
	{
		try
		{
			if (EventSystemType == null)
			{
				return;
			}
			if (on)
			{
				for (int i = _disabledEventSystems.Count - 1; i >= 0; i--)
				{
					Behaviour b = _disabledEventSystems[i];
					if (b == null)
					{
						_disabledEventSystems.RemoveAt(i);
						continue;
					}
					if (b.enabled)
					{
						b.enabled = false; // 되살아났으면 재차단
					}
				}
				_esTick++;
				if (_disabledEventSystems.Count > 0 && _esTick % 30 != 0)
				{
					return; // 새로 생긴 것 탐색은 0.5초 간격(매 프레임 할당 방지)
				}
				UnityEngine.Object[] objs = Resources.FindObjectsOfTypeAll(EventSystemType);
				for (int i = 0; i < objs.Length; i++)
				{
					Behaviour b = objs[i] as Behaviour;
					if (b != null && b.enabled && !_disabledEventSystems.Contains(b))
					{
						b.enabled = false;
						_disabledEventSystems.Add(b);
					}
				}
			}
			else
			{
				for (int i = 0; i < _disabledEventSystems.Count; i++)
				{
					try
					{
						if (_disabledEventSystems[i] != null)
						{
							_disabledEventSystems[i].enabled = true;
						}
					}
					catch
					{
					}
				}
				_disabledEventSystems.Clear();
			}
		}
		catch
		{
		}
	}
}
