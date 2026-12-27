using System.Collections.Concurrent;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace HeadscaleGui.Headscale;

// A panel restart ends all local sessions, so the antiforgery keys can stay in memory.
internal sealed class LocalKeyRepository : IXmlRepository
{
    private readonly ConcurrentQueue<XElement> keys = new();

    public IReadOnlyCollection<XElement> GetAllElements() =>
        keys.Select(key => new XElement(key)).ToArray();

    public void StoreElement(XElement element, string friendlyName) =>
        keys.Enqueue(new XElement(element));
}
