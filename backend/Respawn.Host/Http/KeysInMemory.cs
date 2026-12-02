using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace Respawn.Host.Http;

/// <summary>
/// ASP.NET Core Data Protection with its key ring in memory, gone at each restart.
///
/// Nothing lasting is protected with it: a session is a row of the database, not an encrypted cookie.
/// Only the state another site hands back during a navigation (a Steam link, a sign-in through a
/// provider) is, for the minute it takes, and one started before a restart is started again. Left
/// to its defaults, the key ring writes its keys under the user's home when it can, outside /tmp
/// and the data directory, and warns at each start that they are neither kept nor encrypted.
/// </summary>
internal static class KeysInMemory
{
    public static IServiceCollection AddDataProtectionInMemory(this IServiceCollection services)
    {
        services.AddDataProtection().AddKeyManagementOptions(keys =>
        {
            keys.XmlRepository = new MemoryXmlRepository();
            // A key that never leaves the process has nothing to be encrypted against.
            keys.XmlEncryptor = new NullXmlEncryptor();
        });
        return services;
    }

    /// <summary>The keys, as the key ring writes them, kept in the process alone.</summary>
    internal sealed class MemoryXmlRepository : IXmlRepository
    {
        private readonly Lock _lock = new();
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            lock (_lock)
            {
                return [.. _elements.Select(element => new XElement(element))];
            }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            lock (_lock)
            {
                _elements.Add(new XElement(element));
            }
        }
    }
}
