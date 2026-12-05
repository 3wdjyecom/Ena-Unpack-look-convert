using System;
using System.ComponentModel;

namespace Yoshino_USC
{
    internal enum ConversionTaskState
    {
        Pending,
        Running,
        Done,
        Failed
    }

    internal sealed class ConversionTask : INotifyPropertyChanged
    {
        private int _priority;
        private double _progress;
        private bool _isIndeterminate;
        private string _status = "等待";
        private ConversionTaskState _state = ConversionTaskState.Pending;

        public DumpFileItem File { get; init; } = null!;
        public string FileName => File.FileName;

        public int Priority
        {
            get => _priority;
            set
            {
                if (_priority == value)
                    return;
                _priority = value;
                OnPropertyChanged(nameof(Priority));
            }
        }

        public double Progress
        {
            get => _progress;
            set
            {
                if (Math.Abs(_progress - value) < 0.01)
                    return;
                _progress = value;
                OnPropertyChanged(nameof(Progress));
            }
        }

        public bool IsIndeterminate
        {
            get => _isIndeterminate;
            set
            {
                if (_isIndeterminate == value)
                    return;
                _isIndeterminate = value;
                OnPropertyChanged(nameof(IsIndeterminate));
            }
        }

        public string Status
        {
            get => _status;
            set
            {
                if (_status == value)
                    return;
                _status = value;
                OnPropertyChanged(nameof(Status));
            }
        }

        public ConversionTaskState State
        {
            get => _state;
            set
            {
                _state = value;
                OnPropertyChanged(nameof(State));
                IsIndeterminate = value == ConversionTaskState.Running;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
