using System.Numerics;
using Android.Content;
using Android.Hardware;
using Android.Hardware.Display;
using Android.Views;
using Pace.Core;

namespace Pace.Android;

internal sealed class AndroidMotion : Java.Lang.Object, IMotionSource, ISensorEventListener
{
    private readonly SensorManager? _manager;
    private readonly Sensor? _gyro, _acceleration;
    private readonly Display? _display;
    private Vector3 _linear;
    private bool _usingGyro;
    private Action<MotionSample>? _report;

    public AndroidMotion(Context application)
    {
        _manager = application.GetSystemService(Context.SensorService) as SensorManager;
        _gyro = _manager?.GetDefaultSensor(SensorType.Gyroscope);
        _acceleration = _manager?.GetDefaultSensor(SensorType.LinearAcceleration);
        _display = (application.GetSystemService(Context.DisplayService) as DisplayManager)?.GetDisplay(0);
    }

    public bool Available => _gyro is not null || _acceleration is not null;

    public void Start(Action<MotionSample> report)
    {
        if (_manager is null) return;
        _linear = default;
        _usingGyro = _gyro is not null && _manager.RegisterListener(this, _gyro, SensorDelay.Game);
        var linear = _acceleration is not null && _manager.RegisterListener(this, _acceleration, SensorDelay.Game);
        if (_usingGyro || linear) _report = report;
    }

    public void Stop()
    {
        _report = null;
        _manager?.UnregisterListener(this);
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy) { }

    public void OnSensorChanged(SensorEvent? e)
    {
        if (_report is null || e?.Values is not { Count: >= 3 } values) return;
        var vector = new Vector3(values[0], values[1], values[2]);
        if (e.Sensor?.Type == SensorType.LinearAcceleration)
        {
            _linear = vector;
            if (_usingGyro) return;
            vector = Vector3.Zero;
        }
        _report(new(vector, _linear, (int)(_display?.Rotation ?? SurfaceOrientation.Rotation0) * 90));
    }
}
