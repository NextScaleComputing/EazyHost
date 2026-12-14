using EazyHost.Core.Entities;

namespace EazyHost.Core.Interfaces;

public interface ISystemLogWriter
{
    void Enqueue(SystemLog entry);
}
