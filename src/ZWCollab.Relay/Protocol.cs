namespace ZWCollab.Relay;

public record Hello(string Type, string Token, string Machine);
public record Join(string Type, string Doc);
public record LockMsg(string Type, string Doc, string From, bool Renew, LockPayload Payload);
public record LockPayload(string Handle, int Ttl, string Token);
public record UnlockMsg(string Type, string Doc, string From, UnlockPayload Payload);
public record UnlockPayload(string Handle, string Token);
