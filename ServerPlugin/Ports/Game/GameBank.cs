using System;
using System.Reflection;
using Sandbox.Game.GameSystems.BankingAndCurrency;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The real bank: the game's banking system behind <see cref="IBank"/>. It holds no state and
/// creating it touches nothing; the game is only used when a method runs. The server transfer
/// method is found on first use, not when a command class loads, so loading a command class needs
/// no game types. It fails the same way as before when the method is missing, with a
/// MissingMethodException.
/// </summary>
internal sealed class GameBank : IBank
{
    private static MethodInfo transferServer;

    /// <summary>MyBankingSystem.Transfer_Server, the call that also reaches the clients.</summary>
    private static MethodInfo TransferServer =>
        transferServer ??=
            typeof(MyBankingSystem).GetMethod(
                "Transfer_Server",
                BindingFlags.Instance | BindingFlags.NonPublic
            ) ?? throw new MissingMethodException(nameof(MyBankingSystem), "Transfer_Server");

    // A world without a banking definition starts new accounts at 10,000, as the game's default does
    public long StartingBalance =>
        MyBankingSystem.BankingSystemDefinition?.StartingBalance ?? 10_000;

    public long GetBalance(long accountId) =>
        MyBankingSystem.Static == null ? -1 : MyBankingSystem.GetBalance(accountId);

    public void ChangeBalance(long accountId, long delta)
    {
        if (MyBankingSystem.Static == null)
            return;

        MyBankingSystem.ChangeBalance(accountId, delta);
    }

    public void SetBalance(long accountId, long balance)
    {
        if (MyBankingSystem.Static == null)
            return;

        MyBankingSystem.Static.RemoveAccount(accountId);
        MyBankingSystem.Static.CreateAccount(accountId, balance);
    }

    // RequestTransfer_BroadcastToClients is the network event: called directly it stays on the
    // server, and a client left with its old balance disconnects on the next debit.
    public void Transfer(long fromAccountId, long toAccountId, long amount) =>
        TransferServer.Invoke(
            MyBankingSystem.Static,
            new object[] { fromAccountId, toAccountId, amount }
        );
}
