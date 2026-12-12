// COPYRIGHT 2009, 2010, 2011, 2012, 2013 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team.

// This checks all keys for conflicts.
//#define CHECK_KEYMAP_DUPLICATES

// This logs the raw changes in input state.
//#define DEBUG_RAW_INPUT

// This logs the changes in input state, taking into account any corrections made by the code (e.g. swapped mouse buttons).
//#define DEBUG_INPUT

// This logs every UserCommandInput change from pressed to released.
//#define DEBUG_USER_INPUT

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Input;
#if ANDROID
using Microsoft.Xna.Framework.Input.Touch;
#endif
using Orts.Viewer3D.WebServices.SwitchPanel;
using ORTS.Common.Input;
using ORTS.Settings;
using Game = Orts.Viewer3D.Processes.Game;

namespace Orts.Viewer3D
{
    public static class UserInput
    {
        public static bool ComposingMessage;
        static KeyboardState KeyboardState;
        static MouseState MouseState;
        static KeyboardState LastKeyboardState;
        static MouseState LastMouseState;
        static bool MouseButtonsSwapped;
        public static int MouseSpeedX;
        public static int MouseSpeedY;
        public static RailDriverState RDState;
        public static ExternalDeviceState WebDeviceState = new ExternalDeviceState();

        static InputSettings InputSettings;

#if ANDROID
        static readonly object TouchLock = new object();
        static readonly HashSet<UserCommand> PendingTouchDown = new HashSet<UserCommand>();
        static readonly HashSet<UserCommand> PendingTouchPulses = new HashSet<UserCommand>();
        static HashSet<UserCommand> CurrentTouchDown = new HashSet<UserCommand>();
        static HashSet<UserCommand> LastTouchDown = new HashSet<UserCommand>();
        static readonly HashSet<Keys> PendingVirtualKeysDown = new HashSet<Keys>();
        static readonly HashSet<Keys> PendingVirtualKeyPulses = new HashSet<Keys>();

        public static bool IsTouchDragging { get; private set; }
        public static float TouchDragX { get; private set; }
        public static float TouchDragY { get; private set; }
        public static float TouchPinchDelta { get; private set; }
        public static bool TouchSwipeLeft { get; private set; }
        public static bool TouchSwipeRight { get; private set; }
        static int ActiveTouchId = -1;
        static float LastTouchX;
        static float LastTouchY;
        static float TouchStartX;
        static bool SwipeConsumed;
        static float SmoothDragX;
        static float SmoothDragY;
        static float LastPinchDistance = -1f;
        static int TouchMouseX;
        static int TouchMouseY;
        static bool TouchMouseDown;
        static bool TouchCapturedByPopup;
        static GamePadState LastGamePadState;
        static readonly Dictionary<UserCommand, bool> GamePadDown = new Dictionary<UserCommand, bool>();
        static readonly Dictionary<UserCommand, bool> LastGamePadDown = new Dictionary<UserCommand, bool>();

        public static void SetTouchCommand(UserCommand command, bool isDown)
        {
            lock (TouchLock)
            {
                if (isDown)
                    PendingTouchDown.Add(command);
                else
                    PendingTouchDown.Remove(command);
            }
        }

        public static void PulseTouchCommand(UserCommand command)
        {
            lock (TouchLock)
            {
                PendingTouchPulses.Add(command);
            }
        }

        public static void SetVirtualKey(Keys key, bool isDown)
        {
            lock (TouchLock)
            {
                if (isDown)
                    PendingVirtualKeysDown.Add(key);
                else
                    PendingVirtualKeysDown.Remove(key);
            }
        }

        public static void PulseVirtualKey(Keys key)
        {
            lock (TouchLock)
            {
                PendingVirtualKeyPulses.Add(key);
            }
        }

        public static void ClearTouchCommands()
        {
            lock (TouchLock)
            {
                PendingTouchDown.Clear();
                PendingTouchPulses.Clear();
                PendingVirtualKeysDown.Clear();
                PendingVirtualKeyPulses.Clear();
            }
            ActiveTouchId = -1;
            SmoothDragX = 0f;
            SmoothDragY = 0f;
            LastPinchDistance = -1f;
            TouchMouseDown = false;
            TouchCapturedByPopup = false;
            GamePadDown.Clear();
            LastGamePadDown.Clear();
            LastGamePadState = default;
        }
#endif

#if WINDOWS
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(Keys key);
#endif

        public static void Initialize(Game game)
        {
            RDState = new RailDriverState(game);
        }

        public static void Update(Game game)
        {
            RDState.Update();
            if (Orts.MultiPlayer.MPManager.IsMultiPlayer() && Orts.MultiPlayer.MPManager.Instance().ComposingText) return;
            if (InputSettings == null) InputSettings = game.Settings.Input;
            LastKeyboardState = KeyboardState;
            LastMouseState = MouseState;
            // Make sure we have an "idle" (everything released) keyboard and mouse state if the window isn't active.
            var pressedKeys = GetKeysWithPrintScreenFix(Keyboard.GetState());
#if ANDROID
            lock (TouchLock)
            {
                LastTouchDown = CurrentTouchDown;
                CurrentTouchDown = new HashSet<UserCommand>(PendingTouchDown);
                foreach (var cmd in PendingTouchPulses)
                    CurrentTouchDown.Add(cmd);
                PendingTouchPulses.Clear();

                if (PendingVirtualKeysDown.Count > 0 || PendingVirtualKeyPulses.Count > 0)
                {
                    var merged = new HashSet<Keys>(pressedKeys);
                    foreach (var k in PendingVirtualKeysDown)
                        merged.Add(k);
                    foreach (var k in PendingVirtualKeyPulses)
                        merged.Add(k);
                    PendingVirtualKeyPulses.Clear();
                    pressedKeys = new Keys[merged.Count];
                    merged.CopyTo(pressedKeys);
                }
            }

            IsTouchDragging = false;
            TouchDragX = 0f;
            TouchDragY = 0f;
            TouchPinchDelta = 0f;
            TouchSwipeLeft = false;
            TouchSwipeRight = false;
            bool usedTouchMouse = false;
            if (game.IsActive)
            {
                var touches = TouchPanel.GetState();
                int backW = game.GraphicsDevice?.PresentationParameters.BackBufferWidth ?? TouchPanel.DisplayWidth;
                int backH = game.GraphicsDevice?.PresentationParameters.BackBufferHeight ?? TouchPanel.DisplayHeight;
                var viewer = game.RenderProcess?.Viewer;
                var wm = viewer?.WindowManager;

                if (touches.Count == 1)
                {
                    LastPinchDistance = -1f;
                    var t = touches[0];
                    int mx = TouchPanel.DisplayWidth > 0 ? (int)Math.Round(t.Position.X * backW / (double)TouchPanel.DisplayWidth) : (int)Math.Round(t.Position.X);
                    int my = TouchPanel.DisplayHeight > 0 ? (int)Math.Round(t.Position.Y * backH / (double)TouchPanel.DisplayHeight) : (int)Math.Round(t.Position.Y);
                    TouchMouseX = mx;
                    TouchMouseY = my;

                    if (t.State == TouchLocationState.Pressed)
                    {
                        ActiveTouchId = t.Id;
                        LastTouchX = t.Position.X;
                        LastTouchY = t.Position.Y;
                        TouchStartX = t.Position.X;
                        SwipeConsumed = false;
                        SmoothDragX = 0f;
                        SmoothDragY = 0f;
                        TouchMouseDown = true;
                        usedTouchMouse = true;
                        var pt = new Microsoft.Xna.Framework.Point(mx, my);
                        TouchCapturedByPopup = wm != null && (wm.MouseActiveWindow != null || wm.HasVisiblePopupWindows() && System.Linq.Enumerable.Any(wm.VisibleWindows, w => w.Interactive && w.Location.Contains(pt)));
                    }
                    else if (t.State == TouchLocationState.Moved)
                    {
                        TouchMouseDown = true;
                        usedTouchMouse = true;
                        if (TouchCapturedByPopup || (wm != null && wm.MouseActiveWindow != null))
                        {
                            ActiveTouchId = t.Id;
                            LastTouchX = t.Position.X;
                            LastTouchY = t.Position.Y;
                        }
                        else
                        {
                            float rawDx = 0f;
                            float rawDy = 0f;
                            if (ActiveTouchId == t.Id)
                            {
                                rawDx = Math.Clamp(t.Position.X - LastTouchX, -60f, 60f);
                                rawDy = Math.Clamp(t.Position.Y - LastTouchY, -60f, 60f);
                                if (Math.Abs(rawDx) < 1.2f) rawDx = 0f;
                                if (Math.Abs(rawDy) < 1.2f) rawDy = 0f;

                                if (!SwipeConsumed)
                                {
                                    float totalDx = t.Position.X - TouchStartX;
                                    if (totalDx > 140f)
                                    {
                                        TouchSwipeRight = true;
                                        SwipeConsumed = true;
                                    }
                                    else if (totalDx < -140f)
                                    {
                                        TouchSwipeLeft = true;
                                        SwipeConsumed = true;
                                    }
                                }
                            }
                            ActiveTouchId = t.Id;
                            LastTouchX = t.Position.X;
                            LastTouchY = t.Position.Y;

                            SmoothDragX = SmoothDragX * 0.6f + rawDx * 0.4f;
                            SmoothDragY = SmoothDragY * 0.6f + rawDy * 0.4f;
                            if (Math.Abs(SmoothDragX) > 0.15f || Math.Abs(SmoothDragY) > 0.15f)
                            {
                                TouchDragX = SmoothDragX;
                                TouchDragY = SmoothDragY;
                                IsTouchDragging = true;
                            }
                        }
                    }
                    else
                    {
                        ActiveTouchId = -1;
                        SmoothDragX = 0f;
                        SmoothDragY = 0f;
                        TouchMouseDown = false;
                        TouchCapturedByPopup = false;
                        usedTouchMouse = true;
                    }
                }
                else if (touches.Count == 2)
                {
                    ActiveTouchId = -1;
                    SmoothDragX = 0f;
                    SmoothDragY = 0f;
                    TouchMouseDown = false;
                    TouchCapturedByPopup = false;
                    var t0 = touches[0];
                    var t1 = touches[1];
                    float dx = t0.Position.X - t1.Position.X;
                    float dy = t0.Position.Y - t1.Position.Y;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (LastPinchDistance > 0f && (t0.State == TouchLocationState.Moved || t1.State == TouchLocationState.Moved))
                        TouchPinchDelta = dist - LastPinchDistance;
                    LastPinchDistance = dist;
                }
                else
                {
                    ActiveTouchId = -1;
                    SmoothDragX = 0f;
                    SmoothDragY = 0f;
                    LastPinchDistance = -1f;
                    if (TouchMouseDown)
                    {
                        TouchMouseDown = false;
                        TouchCapturedByPopup = false;
                        usedTouchMouse = true;
                    }
                }
            }
            else
            {
                ActiveTouchId = -1;
                SmoothDragX = 0f;
                SmoothDragY = 0f;
                LastPinchDistance = -1f;
                TouchMouseDown = false;
                TouchCapturedByPopup = false;
            }

            UpdateGamePadInput(game);
#endif
            KeyboardState = game.IsActive ? new KeyboardState(pressedKeys) : new KeyboardState();
#if ANDROID
            var rawMouse = game.IsActive ? Mouse.GetState() : new MouseState(0, 0, LastMouseState.ScrollWheelValue, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            if (usedTouchMouse || TouchMouseDown)
            {
                MouseState = new MouseState(
                    TouchMouseX,
                    TouchMouseY,
                    rawMouse.ScrollWheelValue,
                    TouchMouseDown ? ButtonState.Pressed : ButtonState.Released,
                    rawMouse.MiddleButton,
                    rawMouse.RightButton,
                    rawMouse.XButton1,
                    rawMouse.XButton2);
            }
            else
            {
                MouseState = rawMouse;
            }
#else
            MouseState = game.IsActive ? Mouse.GetState() : new MouseState(0, 0, LastMouseState.ScrollWheelValue, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
#endif
#if WINDOWS
            MouseButtonsSwapped = System.Windows.Forms.SystemInformation.MouseButtonsSwapped;
#else
            MouseButtonsSwapped = false;
#endif

            MouseSpeedX = Math.Abs(MouseState.X - LastMouseState.X);
            MouseSpeedY = Math.Abs(MouseState.Y - LastMouseState.Y);

#if DEBUG_RAW_INPUT
            for (Keys key = 0; key <= Keys.OemClear; key++)
                if (LastKeyboardState[key] != KeyboardState[key])
                    Console.WriteLine("Keyboard {0} changed to {1}", key, KeyboardState[key]);
            if (LastMouseState.LeftButton != MouseState.LeftButton)
                Console.WriteLine("Mouse left button changed to {0}", MouseState.LeftButton);
            if (LastMouseState.MiddleButton != MouseState.MiddleButton)
                Console.WriteLine("Mouse middle button changed to {0}", MouseState.MiddleButton);
            if (LastMouseState.RightButton != MouseState.RightButton)
                Console.WriteLine("Mouse right button changed to {0}", MouseState.RightButton);
            if (LastMouseState.XButton1 != MouseState.XButton1)
                Console.WriteLine("Mouse X1 button changed to {0}", MouseState.XButton1);
            if (LastMouseState.XButton2 != MouseState.XButton2)
                Console.WriteLine("Mouse X2 button changed to {0}", MouseState.XButton2);
            if (LastMouseState.ScrollWheelValue != MouseState.ScrollWheelValue)
                Console.WriteLine("Mouse scrollwheel changed by {0}", MouseState.ScrollWheelValue - LastMouseState.ScrollWheelValue);
#endif
#if DEBUG_INPUT
            var newKeys = GetPressedKeys();
            var oldKeys = GetPreviousPressedKeys();
            foreach (var newKey in newKeys)
                if (!oldKeys.Contains(newKey))
                    Console.WriteLine("Keyboard {0} pressed", newKey);
            foreach (var oldKey in oldKeys)
                if (!newKeys.Contains(oldKey))
                    Console.WriteLine("Keyboard {0} released", oldKey);
            if (IsMouseLeftButtonPressed)
                Console.WriteLine("Mouse left button pressed");
            if (IsMouseLeftButtonReleased)
                Console.WriteLine("Mouse left button released");
            if (IsMouseMiddleButtonPressed)
                Console.WriteLine("Mouse middle button pressed");
            if (IsMouseMiddleButtonReleased)
                Console.WriteLine("Mouse middle button released");
            if (IsMouseRightButtonPressed)
                Console.WriteLine("Mouse right button pressed");
            if (IsMouseRightButtonReleased)
                Console.WriteLine("Mouse right button released");
            if (IsMouseWheelChanged)
                Console.WriteLine("Mouse scrollwheel changed by {0}", MouseWheelChange);
#endif
#if DEBUG_USER_INPUT
            foreach (UserCommand command in Enum.GetValues(typeof(UserCommand)))
            {
                if (UserInput.IsPressed(command))
                    Console.WriteLine("Pressed  {0} - {1}", command, InputSettings.Commands[(int)command]);
                if (UserInput.IsReleased(command))
                    Console.WriteLine("Released {0} - {1}", command, InputSettings.Commands[(int)command]);
            }
#endif
        }

        static Keys[] GetKeysWithPrintScreenFix(KeyboardState keyboardState)
        {
            // When running in fullscreen, Win32's GetKeyboardState (the API behind Keyboard.GetState()) never returns
            // the print screen key as being down. Something is eating it or something. So here we simply query that
            // key directly and forcibly add it to the list of pressed keys.
            var keys = new List<Keys>(keyboardState.GetPressedKeys());
#if WINDOWS
            if ((GetAsyncKeyState(Keys.PrintScreen) & 0x8000) != 0)
                keys.Add(Keys.PrintScreen);
#endif
            return keys.ToArray();
        }

        public static void Handled()
        {
            RDState?.Handled();
            WebDeviceState?.Handled();
        }

        public static bool IsPressed(UserCommand command)
        {
            if (ComposingMessage == true) return false;
#if ANDROID
            if ((CurrentTouchDown.Contains(command) && !LastTouchDown.Contains(command)) ||
                (IsGamePadDown(command) && !WasGamePadDown(command)))
                return true;
#endif
            if (RDState != null && RDState.IsPressed(command))
                return true;
            var setting = InputSettings.Commands[(int)command];
            return (setting.IsKeyDown(KeyboardState) && !setting.IsKeyDown(LastKeyboardState)) ||
                SwitchPanelModule.IsPressed(command);
        }

        public static bool IsReleased(UserCommand command)
        {
            if (ComposingMessage == true) return false;
#if ANDROID
            if ((!CurrentTouchDown.Contains(command) && LastTouchDown.Contains(command)) ||
                (!IsGamePadDown(command) && WasGamePadDown(command)))
                return true;
#endif
            if (RDState != null && RDState.IsReleased(command))
                return true;
            var setting = InputSettings.Commands[(int)command];
            return (!setting.IsKeyDown(KeyboardState) && setting.IsKeyDown(LastKeyboardState)) ||
                SwitchPanelModule.IsReleased(command);
        }

        public static bool IsDown(UserCommand command)
        {
            if (ComposingMessage == true) return false;
#if ANDROID
            if (CurrentTouchDown.Contains(command) || IsGamePadDown(command))
                return true;
#endif
            if (RDState != null && RDState.IsDown(command))
                return true;
            var setting = InputSettings.Commands[(int)command];
            return setting.IsKeyDown(KeyboardState);
        }

        public static Keys[] GetPressedKeys() { return KeyboardState.GetPressedKeys(); }
        public static Keys[] GetPreviousPressedKeys() { return LastKeyboardState.GetPressedKeys(); }

        public static bool IsMouseMoved { get { return MouseState.X != LastMouseState.X || MouseState.Y != LastMouseState.Y; } }
        public static int MouseMoveX { get { return MouseState.X - LastMouseState.X; } }
        public static int MouseMoveY { get { return MouseState.Y - LastMouseState.Y; } }
        public static bool MouseMovedUp {  get { return MouseState.Y < LastMouseState.Y; } }
        public static bool MouseMovedDown {  get { return MouseState.Y > LastMouseState.Y; } }
        public static bool MouseMovedLeft {  get { return MouseState.X < LastMouseState.X; } }
        public static bool MouseMovedRight {  get { return MouseState.X > LastMouseState.X; } }
        public static int MouseX { get { return MouseState.X; } }
        public static int MouseY { get { return MouseState.Y; } }

        public static bool IsMouseWheelChanged { get { return MouseState.ScrollWheelValue != LastMouseState.ScrollWheelValue; } }
        public static int MouseWheelChange { get { return MouseState.ScrollWheelValue - LastMouseState.ScrollWheelValue; } }

        public static bool IsMouseLeftButtonDown { get { return MouseButtonsSwapped ? MouseState.RightButton == ButtonState.Pressed : MouseState.LeftButton == ButtonState.Pressed; } }
        public static bool IsMouseLeftButtonPressed { get { return MouseButtonsSwapped ? MouseState.RightButton == ButtonState.Pressed && LastMouseState.RightButton == ButtonState.Released : MouseState.LeftButton == ButtonState.Pressed && LastMouseState.LeftButton == ButtonState.Released; } }
        public static bool IsMouseLeftButtonReleased { get { return MouseButtonsSwapped ? MouseState.RightButton == ButtonState.Released && LastMouseState.RightButton == ButtonState.Pressed : MouseState.LeftButton == ButtonState.Released && LastMouseState.LeftButton == ButtonState.Pressed; } }

        public static bool IsMouseMiddleButtonDown { get { return MouseState.MiddleButton == ButtonState.Pressed; } }
        public static bool IsMouseMiddleButtonPressed { get { return MouseState.MiddleButton == ButtonState.Pressed && LastMouseState.MiddleButton == ButtonState.Released; } }
        public static bool IsMouseMiddleButtonReleased { get { return MouseState.MiddleButton == ButtonState.Released && LastMouseState.MiddleButton == ButtonState.Pressed; } }

        public static bool IsMouseRightButtonDown { get { return MouseButtonsSwapped ? MouseState.LeftButton == ButtonState.Pressed : MouseState.RightButton == ButtonState.Pressed; } }
        public static bool IsMouseRightButtonPressed { get { return MouseButtonsSwapped ? MouseState.LeftButton == ButtonState.Pressed && LastMouseState.LeftButton == ButtonState.Released : MouseState.RightButton == ButtonState.Pressed && LastMouseState.RightButton == ButtonState.Released; } }
        public static bool IsMouseRightButtonReleased { get { return MouseButtonsSwapped ? MouseState.LeftButton == ButtonState.Released && LastMouseState.LeftButton == ButtonState.Pressed : MouseState.RightButton == ButtonState.Released && LastMouseState.RightButton == ButtonState.Pressed; } }

#if ANDROID
        static bool IsGamePadDown(UserCommand cmd) => GamePadDown.TryGetValue(cmd, out bool v) && v;
        static bool WasGamePadDown(UserCommand cmd) => LastGamePadDown.TryGetValue(cmd, out bool v) && v;

        static void UpdateGamePadInput(Game game)
        {
            LastGamePadDown.Clear();
            foreach (var kv in GamePadDown)
                LastGamePadDown[kv.Key] = kv.Value;
            GamePadDown.Clear();

            if (!game.IsActive)
                return;

            try
            {
                var gp = GamePad.GetState(Microsoft.Xna.Framework.PlayerIndex.One);
                LastGamePadState = gp;
                if (!gp.IsConnected)
                    return;

                GamePadDown[UserCommand.ControlThrottleIncrease] = gp.ThumbSticks.Left.Y > 0.35f;
                GamePadDown[UserCommand.ControlThrottleDecrease] = gp.ThumbSticks.Left.Y < -0.35f;
                GamePadDown[UserCommand.ControlTrainBrakeIncrease] = gp.Triggers.Right > 0.35f;
                GamePadDown[UserCommand.ControlTrainBrakeDecrease] = gp.Triggers.Left > 0.35f;
                GamePadDown[UserCommand.ControlForwards] = gp.DPad.Up == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlBackwards] = gp.DPad.Down == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlDynamicBrakeIncrease] = gp.DPad.Right == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlDynamicBrakeDecrease] = gp.DPad.Left == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlHorn] = gp.Buttons.A == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlBellToggle] = gp.Buttons.B == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlHeadlightIncrease] = gp.Buttons.X == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlSanderToggle] = gp.Buttons.Y == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlEngineBrakeDecrease] = gp.Buttons.LeftShoulder == ButtonState.Pressed;
                GamePadDown[UserCommand.ControlEngineBrakeIncrease] = gp.Buttons.RightShoulder == ButtonState.Pressed;
                GamePadDown[UserCommand.GamePauseMenu] = gp.Buttons.Start == ButtonState.Pressed;
                GamePadDown[UserCommand.DisplayTrackMonitorWindow] = gp.Buttons.Back == ButtonState.Pressed;

                if (Math.Abs(gp.ThumbSticks.Right.X) > 0.18f || Math.Abs(gp.ThumbSticks.Right.Y) > 0.18f)
                {
                    TouchDragX += gp.ThumbSticks.Right.X * 14f;
                    TouchDragY -= gp.ThumbSticks.Right.Y * 14f;
                    IsTouchDragging = true;
                }
            }
            catch { }
        }
#endif
    }
}
