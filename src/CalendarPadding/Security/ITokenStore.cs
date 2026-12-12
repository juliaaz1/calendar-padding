namespace CalendarPadding.Security;

public interface ITokenStore
{
    string Name { get; }

    string Protection { get; }

    byte[]? Read();

    void Write(byte[] data);

    void Delete();
}
