namespace DogfightThreatAI.Core.Session
{
    // Increment when room admission or the serialized gameplay protocol changes.
    public static class RoomAdmissionProtocol
    {
        public const int Version = 5;
        public const int SpectatorCapacity = 1;
        public const float ReconnectSeconds = 30f;
        public const string VersionHeader = "X-Dogfight-Protocol";
        public const string GuestHeader = "X-Dogfight-Guest";
    }
}
