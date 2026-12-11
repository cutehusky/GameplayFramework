using System;
using R3;

namespace Frameworks.Scripts.Core.UI
{
    // The sort orders of one backend list, for a "Sort: …" button that moves to the next order on each tap.
    // Values are the API's ?sort= values (FriendSorts, GroupSorts); the first option is the list's default.
    public sealed class SortChoice : IDisposable
    {
        private readonly (string Value, string Label)[] _options;
        private readonly ReactiveProperty<int> _index = new(0);

        public SortChoice(params (string Value, string Label)[] options)
        {
            if (options == null || options.Length == 0)
                throw new ArgumentException("A sort needs at least one option.", nameof(options));
            _options = options;
        }

        // The ?sort= value to send.
        public string Value => _options[_index.Value].Value;

        public string Label => _options[_index.Value].Label;

        // Fires with the new label when the sort changes.
        public Observable<string> LabelChanged => _index.Select(index => _options[index].Label);

        public void Next() => _index.Value = (_index.Value + 1) % _options.Length;

        public void Dispose() => _index.Dispose();
    }
}
