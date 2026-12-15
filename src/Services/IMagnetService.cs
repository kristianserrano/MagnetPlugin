namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using Loupedeck.MagnetPlugin.Models;

    internal interface IMagnetService : IDisposable
    {
        MagnetCatalog CurrentCatalog { get; }

        event EventHandler<MagnetCatalog>? CatalogChanged;

        Boolean Reload();

        Boolean TryGetCommand(String commandId, out MagnetCommand? command);

        Boolean TryExecuteCommand(String commandId);
    }
}
