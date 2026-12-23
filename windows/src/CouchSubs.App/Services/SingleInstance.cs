// SPDX-License-Identifier: AGPL-3.0-only

using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CouchSubs.App.Services;

/// <summary>
/// Tek kopya: aynı oturumda iki CouchSubs birden çalışmaz. İki kopya aynı PS5'e bağlanmaya çalışır ("PS5: bağlantı yok
/// (InUse)"), aynı TV'ye aynı anda kurulum/bağlantı açar ve aynı günlüklere yazar. İkinci açılış adlı Mutex'i alamazsa
/// birinci kopyanın penceresini öne getirir (kayıtlı pencere iletisiyle; pencere tepside gizliyse de gösterilir) ve
/// çıkar. Güncellemeden sonra yeniden açılışta eski süreç birkaç saniye içinde kapanır; bu yüzden Mutex için kısa
/// süre beklenir. Mac'te macOS uygulamayı zaten tek kopya açar (Finder/Dock ikinci açılışta var olan pencereyi öne
/// getirir); orada ayrı kod gerekmez.
/// </summary>
internal static partial class SingleInstance
{
    private const string MutexName = @"Local\AcikAkis.TekKopya";
    private const int AnyProcess = -1; // ASFW_ANY
    private static readonly IntPtr Broadcast = new(0xFFFF); // HWND_BROADCAST

    /// <summary>Süreç boyunca tutulur (çöp toplayıcı bırakmasın).</summary>
    private static Mutex? held;

    /// <summary>Birinci kopyaya "pencereni göster" iletisi (her iki süreçte aynı numara).</summary>
    public static readonly uint ShowMessage = RegisterWindowMessage("CouchSubs.PencereyiGoster");

    /// <summary>Bu süreç tek kopya mı; değilse birinci kopyayı öne getirip false döner.</summary>
    public static bool Acquire(TimeSpan wait)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: false, MutexName);
            bool owned;
            try { owned = mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { owned = true; } // önceki kopya çöktü
            if (owned)
            {
                held = mutex;
                return true;
            }
            mutex.Dispose();
            AllowSetForegroundWindow(AnyProcess);
            PostMessage(Broadcast, ShowMessage, IntPtr.Zero, IntPtr.Zero);
            return false;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // Mutex açılamazsa uygulama yine açılır (eski davranış).
            StartupGuard.Log("Tek kopya denetimi yapılamadı", error);
            return true;
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
