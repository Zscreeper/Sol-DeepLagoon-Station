using Content.Server._DeepLagoon.Reconstruction;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class TerminalTraceTests
{
    [TestCase("OpenBoundInterfaceMessage")]
    [TestCase("CargoPalletSellMessage")]
    [TestCase("DiskConsolePrintDiskMessage")]
    [TestCase("AnalysisConsoleScanButtonPressedMessage")]
    [TestCase("BatterySetInputBreakerMessage")]
    [TestCase("ParticleAcceleratorSetEnableMessage")]
    [TestCase("PirateBountyAcceptMessage")]
    [TestCase("RedeemMedicalBountyMessage")]
    [TestCase("ShuttleRepairSnapshotMessage")]
    [TestCase("PdaLockUplinkMessage")]
    [TestCase("RingerSetRingtoneMessage")]
    [TestCase("SurveillanceCameraMonitorSwitchMessage")]
    [TestCase("SurveillanceCameraSetupSetNetwork")]
    [TestCase("AirAlarmUpdateDeviceDataMessage")]
    [TestCase("NetworkConfiguratorToggleLinkMessage")]
    [TestCase("ReactorControlRodModifyMessage")]
    [TestCase("PsionicsRecordChangeStatus")]
    [TestCase("PdaRequestUpdateInterfaceMessage")]
    [TestCase("CargoConsoleApproveOrderMessage")]
    [TestCase("LatheSyncRequestMessage")]
    [TestCase("SetInertiaDampeningRequest")]
    [TestCase("CommunicationsConsoleCallEmergencyShuttleMessage")]
    [TestCase("ConsoleUnlockTechnologyMessage")]
    [TestCase("SafetyDepositPurchaseMessage")]
    [TestCase("WriteToTargetAccessReaderIdMessage")]
    [TestCase("MarketPurchaseMessage")]
    [TestCase("CMVendorVendBuiMsg")]
    [TestCase("DockRequestMessage")]
    [TestCase("FireControlAimMessage")]
    [TestCase("MusicSearchRequestMessage")]
    [TestCase("ExchangeRequest")]
    [TestCase("UnknownMessage")]
    [TestCase("AdminChatMessage")]
    [TestCase("WalletPasswordMessage")]
    [TestCase("PaymentTerminalAction")]
    [TestCase("VendingMachineEjectMessage")]
    public void FallbackDoesNotRecordRefreshesSensitiveOrSpecializedMessages(string type)
    {
        Assert.That(TerminalTraceSystem.Describe(type), Is.Null);
    }

    [TestCase("ShuttlePortButtonPressedMessage")]
    [TestCase("ThrusterToggleMessage")]
    [TestCase("StationBankWithdrawMessage", false)]
    public void RequestNeverClaimsSuccessfulExecution(string type, bool fallback = true)
    {
        var text = TerminalTraceSystem.Describe(type);
        if (fallback)
            Assert.That(text, Does.StartWith("Запрос"));
        else
            Assert.That(text, Is.Null);
    }
}
