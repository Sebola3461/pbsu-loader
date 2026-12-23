using System;
using System.Collections.Generic;

namespace PbsuLoader
{
    /// <summary>Velocidade e tempo restante pela média dos últimos segundos, para o número não pular na tela.</summary>
    sealed class TransferEstimate
    {
        static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
        static readonly TimeSpan MinimumSample = TimeSpan.FromSeconds(2);

        readonly Queue<KeyValuePair<TimeSpan, long>> _samples = new Queue<KeyValuePair<TimeSpan, long>>();

        /// <summary>Null enquanto não há medida suficiente.</summary>
        public double? BytesPerSecond { get; private set; }
        public TimeSpan? Remaining { get; private set; }

        public void Add(TimeSpan now, long done, long total)
        {
            _samples.Enqueue(new KeyValuePair<TimeSpan, long>(now, done));
            while (now - _samples.Peek().Key > Window && _samples.Count > 2) _samples.Dequeue();

            var first = _samples.Peek();
            var elapsed = now - first.Key;
            if (elapsed < MinimumSample) return;
            BytesPerSecond = (done - first.Value) / elapsed.TotalSeconds;
            Remaining = BytesPerSecond > 0 ? TimeSpan.FromSeconds((total - done) / BytesPerSecond.Value) : (TimeSpan?)null;
        }
    }
}
