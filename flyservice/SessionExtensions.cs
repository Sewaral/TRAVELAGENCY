using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

public static class SessionExtensions
{
    // Save any object to session
    public static void Set<T>(this ISession session, string key, T value)
    {
        session.SetString(key, JsonConvert.SerializeObject(value));
    }

    // Retrieve any object from session
    public static T Get<T>(this ISession session)
    {
        var value = session.GetString(typeof(T).Name); // use type name as key
        return value == null ? default(T) : JsonConvert.DeserializeObject<T>(value);
    }

    // Overload to specify key explicitly
    public static T Get<T>(this ISession session, string key)
    {
        var value = session.GetString(key);
        return value == null ? default(T) : JsonConvert.DeserializeObject<T>(value);
    }
}
