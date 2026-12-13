using System.ComponentModel;
using SDRSharp.Common;
using SDRSharp.FT8Decoder.Log;
using SDRSharp.Radio;

namespace SDRSharp.FT8Decoder;

public sealed class Ft8Plugin : ISharpPlugin, ICanLazyLoadGui, IExtendedNameProvider, ISupportStatus
{
    private ISharpControl? _control;
    private IfProcessor? _processor;
    private DecoderPanel? _panel;
    private readonly Storage _storage = new(Storage.DefaultFolder);

    public string DisplayName => "FT8 Decoder";
    public string MenuItemName => DisplayName;
    public string Category => "Decoders";
    public bool IsActive => _processor?.Enabled == true;
    public UserControl Gui
    {
        get
        {
            LoadGui();
            return _panel!;
        }
    }

    public void Initialize(ISharpControl control)
    {
        _control = control;
        _processor = new IfProcessor(_storage);
        control.RegisterStreamHook(_processor, ProcessorType.PostIF);
        control.PropertyChanged += Changed;
    }

    public void LoadGui()
    {
        if (_panel != null || _control == null || _processor == null) return;
        _panel = new DecoderPanel(_control, _processor, _storage, UpdateReceiver);
        UpdateReceiver();
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is "StartRadio" or "StopRadio" or "FilterBandwidth" or "CenterFrequency")
            _processor?.InvalidateSlot();
        if (args.PropertyName is "Frequency" or "DetectorType" or "StartRadio" or "StopRadio" or "IsPlaying")
            UpdateReceiver();
    }

    private void UpdateReceiver()
    {
        if (_control == null || _processor == null) return;
        _processor.SetDial(_control.Frequency);
        _processor.Bandwidth = _control.FilterBandwidth;
        _processor.Enabled = _panel?.Listening == true && _control.IsPlaying &&
                             _control.DetectorType == DetectorType.USB;
    }

    public void Close()
    {
        if (_control == null || _processor == null) return;
        _control.PropertyChanged -= Changed;
        _processor.Enabled = false;
        _control.UnregisterStreamHook(_processor);
        _processor.Dispose();
        _panel?.Dispose();
        _panel = null;
        _control = null;
        _processor = null;
    }
}
