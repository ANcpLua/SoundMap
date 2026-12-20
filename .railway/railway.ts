import { defineRailway, preserve, project, service, volume } from "railway/iac";

export default defineRailway(() => {
  const soundmapVolume = volume("soundmap-volume", { alerts: { usage: { "100": {}, "80": {}, "95": {} } }, allowOnlineResize: true, region: "europe-west4-drams3a", sizeMB: 50000 });
  const SoundMap = service("SoundMap", {
    build: { buildEnvironment: "V3", builder: "DOCKERFILE", dockerfilePath: "Dockerfile" },
    healthcheck: "/health",
    healthcheckTimeout: 60,
    replicas: { "europe-west4-drams3a": 1 },
    deploy: { restartPolicyMaxRetries: 3 },
    networking: { privateNetworkEndpoint: "soundmap" },
    volumeMounts: { "/feedback": soundmapVolume },
    env: { RAILWAY_RUN_UID: preserve(), SOUNDMAP_FEEDBACK_KEY: preserve(), SOUNDMAP_FEEDBACK_PATH: preserve() },
  });

  return project("SoundMap", {
    resources: [SoundMap, soundmapVolume],
  });
});
