using DatasetHub.Core;
using Prism.Ioc;
using Prism.Modularity;

namespace DatasetHub.Modules.DevelopmentPc;

public sealed class DevelopmentPcModule : IModule
{
    public void RegisterTypes(IContainerRegistry registry) =>
        registry.RegisterForNavigation<DevelopmentPcView, DevelopmentPcViewModel>("DevelopmentPc");

    public void OnInitialized(IContainerProvider provider) =>
        provider.Resolve<IMenuRegistry>().Register(new("개발 PC 연결", "DevelopmentPc"));
}
