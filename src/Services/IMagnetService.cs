namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Threading;
    using Loupedeck.MagnetPlugin.Models;

    internal interface IMagnetService : IDisposable
    {
        MagnetCatalog CurrentCatalog { get; }

        MagnetRawCatalog CurrentRawCatalog { get; }

        MagnetLayout CurrentLayout { get; }

        event EventHandler<MagnetCatalog>? CatalogChanged;

        Boolean Reload(CancellationToken cancellationToken = default);

        void ReloadAsync();

        MagnetApplyLayoutResult ApplyLayout(MagnetLayout layout);

        Boolean TryGetCommand(String commandId, out MagnetCommand? command);

        Boolean TryExecuteCommand(String commandId);
    }
}
