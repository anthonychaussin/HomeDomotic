import { useQuery } from "@tanstack/react-query";
import { api, byKind, type ConfigItem, type Device } from "../lib/api";

export function useHomeData(enabled = true) {
  const devices = useQuery({
    queryKey: ["devices"],
    queryFn: () => api<Device[]>("devices"),
    refetchInterval: 10000,
    enabled,
  });
  const config = useQuery({
    queryKey: ["config"],
    queryFn: () => api<ConfigItem[]>("config"),
    refetchInterval: 10000,
    enabled,
  });
  const status = useQuery({
    queryKey: ["status"],
    queryFn: () => api<{ mqttConnected: boolean; cloudEnabled: boolean }>("status"),
    refetchInterval: 10000,
    enabled,
  });
  const configs = config.data || [];
  return {
    devices: devices.data || [],
    configs,
    rooms: byKind(configs, "room"),
    assignments: byKind(configs, "assignment"),
    openings: byKind(configs, "opening"),
    scenarios: byKind(configs, "automation"),
    settings: byKind(configs, "settings")[0],
    mode: byKind(configs, "mode")[0],
    networkDevices: byKind(configs, "network_device"),
    exceptions: byKind(configs, "schedule_exception"),
    status: status.data,
    loading: devices.isLoading || config.isLoading,
    error: devices.error || config.error || status.error,
    refresh: () => {
      void devices.refetch();
      void config.refetch();
      void status.refetch();
    },
  };
}
