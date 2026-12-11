using System;
using Android.Util;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;

namespace Orts.Android;

/// <summary>
/// Phase 1 verification game: blank/triangle GLES3 scene, touch detection, and 60 fps telemetry.
/// </summary>
public class Phase1Game : Game
{
    private const string LogTag = "OpenRails";

    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect? _basicEffect;
    private VertexPositionColor[]? _triangleVertices;

    private int _frameCount;
    private double _fpsTimer;
    private int _touchCount;
    private bool _isTouching;
    private Vector2 _lastTouchPos;

    public Phase1Game()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            IsFullScreen = true,
            SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight
        };
        IsFixedTimeStep = true;
        TargetElapsedTime = TimeSpan.FromSeconds(1.0 / 60.0);
    }

    protected override void Initialize()
    {
        base.Initialize();
        TouchPanel.EnabledGestures = GestureType.Tap | GestureType.FreeDrag;
        Log.Info(LogTag, $"Phase1Game initialized: {GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height}");
    }

    protected override void LoadContent()
    {
        _basicEffect = new BasicEffect(GraphicsDevice)
        {
            VertexColorEnabled = true
        };

        _triangleVertices = new[]
        {
            new VertexPositionColor(new Vector3(0f, 0.6f, 0f), Color.Gold),
            new VertexPositionColor(new Vector3(0.6f, -0.6f, 0f), Color.Crimson),
            new VertexPositionColor(new Vector3(-0.6f, -0.6f, 0f), Color.DeepSkyBlue)
        };
    }

    protected override void Update(GameTime gameTime)
    {
        var touches = TouchPanel.GetState();
        bool touchingNow = touches.Count > 0;
        if (touchingNow)
        {
            _lastTouchPos = touches[0].Position;
            if (!_isTouching)
            {
                _touchCount++;
                Log.Info(LogTag, $"Touch #{_touchCount} at ({_lastTouchPos.X:F0}, {_lastTouchPos.Y:F0})");
            }
        }
        _isTouching = touchingNow;

        _fpsTimer += gameTime.ElapsedGameTime.TotalSeconds;
        _frameCount++;
        if (_fpsTimer >= 1.0)
        {
            double fps = _frameCount / _fpsTimer;
            Log.Info(LogTag, $"FPS: {fps:F1} | Touches: {_touchCount} | Active: {_isTouching}");
            _frameCount = 0;
            _fpsTimer = 0.0;
        }

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var bg = _isTouching ? new Color(30, 80, 140) : new Color(18, 28, 48);
        GraphicsDevice.Clear(bg);

        if (_basicEffect != null && _triangleVertices != null)
        {
            float angle = (float)gameTime.TotalGameTime.TotalSeconds;
            _basicEffect.World = Matrix.CreateRotationZ(angle * 0.5f);
            _basicEffect.View = Matrix.Identity;
            _basicEffect.Projection = Matrix.Identity;

            foreach (var pass in _basicEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, _triangleVertices, 0, 1);
            }
        }

        base.Draw(gameTime);
    }
}
