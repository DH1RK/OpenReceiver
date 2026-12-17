using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace opentuner.MediaPlayers
{
    public abstract class OTMediaPlayer
    {
        public abstract int getID();
        public abstract event EventHandler<MediaStatus> onVideoOut;
        public abstract void Initialize(CircularBuffer TSDataQueue);
        public abstract void Initialize(CircularBuffer TSDataQueue, int ID);

        public abstract void Close();
        public abstract void Play();
        public abstract void Stop();
        public abstract void SnapShot(string FileName);
        public abstract void SetVolume(int Volume);
        public abstract int GetVolume();

        // the volume scale changed (AudioCurve, #357): set the same slider position again
        public virtual void ReapplyVolume() { SetVolume(GetVolume()); }

        // Audio balance of this player, -100 (left ear only) .. 0 (centre, both ears) .. +100 (right ear only), see AudioBalance (#257).
        // A player without a way to pan keeps the default: it plays in the centre.
        public virtual bool SupportsBalance { get { return false; } }
        public virtual void SetBalance(int Balance) { }
        public virtual int GetBalance() { return 0; }

        // why the player does not show the stream any more although it should, "" while all is well (#410)
        public virtual string Fault { get { return ""; } }

        public abstract string GetName();
    }
}
