using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace VntdWardrobe;

/// <summary>Dwa programy na tych samych danych nadpisywałyby sobie zmiany, więc drugi tylko pokazuje okno pierwszego.</summary>
public static class OneCopy
{
    static Mutex? mine;

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

    /// <summary>Zwraca false, gdy program z tym folderem danych już działa.</summary>
    /// <param name="show">Wywoływane w tle, gdy ktoś próbuje otworzyć program drugi raz.</param>
    public static bool Take(string root, Action show, int patience = 1500)
    {
        var name = "VntdWardrobe-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToLowerInvariant())))[..16];
        var mutex = new Mutex(false, name);
        var call = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-pokaz");
        if (!Wait(mutex, 0))
        {
            AllowSetForegroundWindow(-1);
            call.Set();
            // Poprzednie okno mogło się właśnie zamykać. Wtedy zaraz zwolni miejsce.
            if (!Wait(mutex, patience)) { mutex.Dispose(); call.Dispose(); return false; }
            call.Reset();
        }
        mine = mutex;
        ThreadPool.RegisterWaitForSingleObject(call, (_, _) => show(), null, -1, false);
        return true;
    }

    static bool Wait(Mutex m, int time)
    {
        try { return m.WaitOne(time); }
        catch (AbandonedMutexException) { return true; }
    }
}
