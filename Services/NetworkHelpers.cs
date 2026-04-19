using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Clipcat.Services;

public static class NetworkHelpers
{
    public static IPAddress GetActiveLocalIPv4()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            var properties = nic.GetIPProperties();
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(unicast.Address))
                {
                    return unicast.Address;
                }
            }
        }

        return IPAddress.Loopback;
    }

    public static int BindWithPortFallback(IPAddress ipAddress, int startPort, out TcpListener listener)
    {
        var port = startPort;

        while (true)
        {
            try
            {
                listener = new TcpListener(ipAddress, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                port++;
            }
        }
    }
}
