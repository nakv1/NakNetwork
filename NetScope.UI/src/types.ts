export type ThemeMode = 'dark' | 'light';
export type PaletteName = 'champagne' | 'emerald' | 'mono';
export type UiMode = 'simple' | 'engineer';
export type LanguageCode = 'ru' | 'en';

export type NavSection =
  | 'overview'
  | 'wifi'
  | 'dns'
  | 'tests'
  | 'adapter'
  | 'lan'
  | 'router'
  | 'settings';

export type WifiTab = 'table' | 'spectrum' | 'advisor';

export interface AppSettings {
  theme: ThemeMode;
  palette: PaletteName;
  mode: UiMode;
  language: LanguageCode;
  smartHomeNoDfs: boolean;
}

export interface AppInfo {
  version: string;
  machineName: string;
  osVersion: string;
  isAdministrator: boolean;
  canSelfUpdate?: boolean;
  wasJustUpdated?: boolean;
  startupSection?: string;
  rollbackJournalPath: string;
  historyPath: string;
  settings: AppSettings;
}

export interface UpdateCheckResult {
  checked: boolean;
  available: boolean;
  currentVersion: string;
  latestVersion: string;
  releaseUrl: string;
  exeDownloadUrl: string;
  shaDownloadUrl: string;
  canSelfUpdate: boolean;
  releaseNotes: string[];
  errorMessage?: string | null;
}

export interface ReleaseNotesResult {
  version: string;
  items: string[];
  url: string;
}

export interface UpdateProgressEvent {
  percent: number;
  stage: string;
}

export interface DualPingSample {
  sequence: number;
  timestampLocal: string;
  routerTarget: string;
  internetTarget: string;
  routerMs?: number | null;
  internetMs?: number | null;
  routerLossPercent: number;
  internetLossPercent: number;
  routerAvgMs?: number | null;
  internetAvgMs?: number | null;
  routerJitterMs?: number | null;
  internetJitterMs?: number | null;
  verdict: string;
  verdictCode: 'ok' | 'wifi' | 'isp' | 'both';
}

export interface GameServerPingItem {
  id: string;
  game: string;
  region: string;
  host: string;
  method: string;
  sent: number;
  received: number;
  lossPercent: number;
  minMs?: number | null;
  avgMs?: number | null;
  maxMs?: number | null;
  jitterMs?: number | null;
}

export interface GamePingBenchmarkResult {
  timestampUtc: string;
  servers: GameServerPingItem[];
  bestServerLabel?: string | null;
}

// ===== Wi-Fi =====
export type WifiBand = 'Unknown' | 'Band24GHz' | 'Band5GHz' | 'Band6GHz';

export interface WifiNetworkInfo {
  ssid: string;
  isHidden: boolean;
  bssid: string;
  vendor: string;
  isKnownIoTVendor: boolean;
  rssiDbm: number;
  signalQuality: number;
  frequencyMhz: number;
  band: WifiBand;
  channel: number;
  channelWidthMhz: number;
  channelRangeStart: number;
  channelRangeEnd: number;
  channelRangeLabel: string;
  isDfs: boolean;
  phyType: string;
  wifiGeneration: string;
  maxSpeedMbps: number;
  security: string;
  cipher: string;
  countryCode: string;
  wpsConfigured?: boolean | null;
  routerModel: string;
  wpsManufacturer: string;
  stationsCount?: number | null;
  channelUtilizationPercent?: number | null;
  isConnected: boolean;
  isOwnCompanionDevice: boolean;
  bssType: string;
  informationElementsCount: number;
}

export interface WifiInterfaceInfo {
  interfaceGuid: string;
  description: string;
  state: string;
  profileName: string;
  connectedSsid: string;
  connectedBssid: string;
  signalQuality: number;
  rxRateMbps: number;
  txRateMbps: number;
  channel: number;
  phyType: string;
  band: WifiBand;
}

export interface WifiScanResult {
  timestampUtc: string;
  interfaces: WifiInterfaceInfo[];
  networks: WifiNetworkInfo[];
  locationPermissionDenied: boolean;
  errorMessage?: string | null;
}

export interface ChannelScore {
  channel: number;
  band: WifiBand;
  isDfs: boolean;
  allowedInCurrentMode: boolean;
  score: number;
  directNetworksCount: number;
  overlappingNetworksCount: number;
  strongestNeighborRssiDbm: number;
  interferenceWeight: number;
}

export interface BandRecommendation {
  band: WifiBand;
  ownSsid?: string | null;
  ownBssid?: string | null;
  currentChannel?: number | null;
  currentWidthMhz?: number | null;
  currentRssiDbm?: number | null;
  currentChannelScore?: number | null;
  recommendedChannel: number;
  recommendedWidthMhz: number;
  recommendedChannelScore: number;
  recommendedIsDfs: boolean;
  shouldChange: boolean;
  summary: string;
  reasons: string[];
  warnings: string[];
  channelScores: ChannelScore[];
}

export interface ChannelAdviceReport {
  smartHomeCompatibilityMode: boolean;
  band24?: BandRecommendation | null;
  band5?: BandRecommendation | null;
  detectedCompanionDevices: WifiNetworkInfo[];
  bandSteeringDetected?: boolean;
  meshOrRepeaterDetected?: boolean;
  routerHints?: string[];
}

export interface WifiScanPayload {
  scan: WifiScanResult;
  advice: ChannelAdviceReport;
}

export interface RadarSamplePayload {
  timestampUtc: string;
  interfaceInfo?: WifiInterfaceInfo | null;
  targetNetwork?: WifiNetworkInfo | null;
  networksCount: number;
  locationPermissionDenied: boolean;
  errorMessage?: string | null;
}

// ===== Diagnostics & Fixes =====
export type DiagnosticSeverity = 'Ok' | 'Info' | 'Warning' | 'Critical';

export interface DiagnosticCheck {
  id: string;
  title: string;
  category: string;
  severity: DiagnosticSeverity;
  summary: string;
  details: string;
  recommendation: string;
  canAutoFix: boolean;
  fixId?: string | null;
  technicalData: Record<string, string>;
}

export interface NetworkAdapterInfo {
  name: string;
  description: string;
  status: string;
  interfaceIndex: number;
  interfaceGuid: string;
  macAddress: string;
  linkSpeed: string;
  isUp: boolean;
  isWifi: boolean;
  isVirtual: boolean;
  isVpn: boolean;
  isHardware: boolean;
  ipv4Addresses: string[];
  gateways: string[];
  dnsServers: string[];
}

export interface DefaultRouteInfo {
  interfaceIndex: number;
  interfaceAlias: string;
  nextHop: string;
  routeMetric: number;
  interfaceMetric: number;
  totalMetric: number;
  isVpnOrTunnel: boolean;
}

export interface FixActionDescriptor {
  id: string;
  title: string;
  description: string;
  actionType: string;
  targetAdapter?: string | null;
  componentId?: string | null;
  requiresAdmin: boolean;
  expectedImpact: string;
}

export interface SystemDiagnosticsReport {
  timestampUtc: string;
  isAdministrator: boolean;
  machineName: string;
  osVersion: string;
  healthScore: number;
  overallSummary: string;
  primaryWifiAdapterName?: string | null;
  primaryWifiAdapterDescription?: string | null;
  adapters: NetworkAdapterInfo[];
  defaultRoutes: DefaultRouteInfo[];
  checks: DiagnosticCheck[];
  availableFixes: FixActionDescriptor[];
  errors: string[];
}

export interface FixSnapshot {
  snapshotId: string;
  createdUtc: string;
  fixId: string;
  fixTitle: string;
  actionType: string;
  targetAdapter?: string | null;
  componentId?: string | null;
  previousState: Record<string, string>;
  appliedState: Record<string, string>;
  isRolledBack: boolean;
  rolledBackUtc?: string | null;
}

export interface FixExecutionResult {
  success: boolean;
  requiresAdmin: boolean;
  message: string;
  snapshotId?: string | null;
  commandOutput?: string | null;
  errorMessage?: string | null;
}

// ===== Network Tools =====
export interface MtrHopStat {
  hop: number;
  ipAddress: string;
  hostname: string;
  sent: number;
  received: number;
  lost: number;
  lossPercent: number;
  lastMs?: number | null;
  minMs?: number | null;
  avgMs?: number | null;
  maxMs?: number | null;
  jitterMs?: number | null;
  isDestination: boolean;
  isTimeoutOnly: boolean;
}

export interface MtrResult {
  timestampUtc: string;
  targetHost: string;
  resolvedIp: string;
  roundsCompleted: number;
  totalRounds: number;
  reachedDestination: boolean;
  hops: MtrHopStat[];
  verdict: string;
  errorMessage?: string | null;
}

export interface DnsBenchmarkItem {
  serverName: string;
  ipAddress: string;
  isSystemCurrent: boolean;
  note: string;
  queriesSent: number;
  queriesSucceeded: number;
  lossPercent: number;
  minMs?: number | null;
  avgMs?: number | null;
  maxMs?: number | null;
  resolvedIps: string[];
  status: string;
}

export interface DnsBenchmarkResult {
  timestampUtc: string;
  testDomain: string;
  roundsPerServer: number;
  currentSystemDnsServers: string[];
  results: DnsBenchmarkItem[];
  fastestServerName?: string | null;
  fastestServerIp?: string | null;
  recommendation: string;
}

export interface LanDeviceInfo {
  ipAddress: string;
  macAddress: string;
  vendor: string;
  isIoT: boolean;
  hostname: string;
  isGateway: boolean;
  isLocalHost: boolean;
  pingMs?: number | null;
  isReachable: boolean;
  source: string;
}

export interface LanScanResult {
  timestampUtc: string;
  adapterName: string;
  localIp: string;
  subnetMask: string;
  subnetCidr: string;
  gatewayIp: string;
  durationMs: number;
  devices: LanDeviceInfo[];
  errorMessage?: string | null;
}

export interface HostPingSummary {
  host: string;
  sent: number;
  received: number;
  lossPercent: number;
  minMs?: number | null;
  avgMs?: number | null;
  maxMs?: number | null;
  errorMessage?: string | null;
}

export interface BufferbloatResult {
  timestampUtc: string;
  pingTarget: string;
  probeMethod: string;
  idlePingAvgMs?: number | null;
  idlePingMinMs?: number | null;
  idlePingMaxMs?: number | null;
  idleJitterMs?: number | null;
  loadedPingAvgMs?: number | null;
  loadedPingMaxMs?: number | null;
  loadedJitterMs?: number | null;
  latencyIncreaseMs?: number | null;
  peakIncreaseMs?: number | null;
  estimatedDownloadMbps?: number | null;
  grade: string;
  verdict: string;
  errorMessage?: string | null;
}

export interface SpeedTestResult {
  timestampUtc: string;
  serverLabel: string;
  probeMethod: string;
  pingMs?: number | null;
  jitterMs?: number | null;
  downloadMbps?: number | null;
  uploadMbps?: number | null;
  downloadBytes: number;
  uploadBytes: number;
  verdict: string;
  errorMessage?: string | null;
}

export interface LineCheckStep {
  id: string;
  title: string;
  status: 'ok' | 'warn' | 'fail';
  metric: string;
  detail: string;
}

export interface LineCheckResult {
  timestampUtc: string;
  steps: LineCheckStep[];
  overallStatus: 'ok' | 'warn' | 'fail';
  verdict: string;
  gatewayIp?: string | null;
}

export interface NetworkRepairResult {
  success: boolean;
  requiresAdmin: boolean;
  rebootRecommended: boolean;
  action: string;
  message: string;
  output: string;
}

export interface AdapterDnsState {
  adapterName: string;
  description: string;
  isUp: boolean;
  isVpn: boolean;
  isVirtual: boolean;
  isDhcp: boolean;
  dnsServers: string[];
  activePresetId: string;
  activePresetName: string;
}

export interface DnsApplyResult {
  success: boolean;
  requiresAdmin: boolean;
  message: string;
  updatedAdapters: string[];
  currentStates: AdapterDnsState[];
}

export interface NetworkIncidentEvent {
  timestampLocal: string;
  source: string;
  eventId: number;
  severity: 'crit' | 'warn' | 'info';
  title: string;
  explanation: string;
}

export interface NetworkEventsReport {
  timestampUtc: string;
  hoursAnalyzed: number;
  dnsProbeFailuresCount: number;
  driverErrorsCount: number;
  portExhaustionCount: number;
  wifiDisconnectsCount: number;
  summary: string;
  events: NetworkIncidentEvent[];
}

export interface NetworkAppUsage {
  processId: number;
  processName: string;
  executablePath: string;
  establishedConnections: number;
  externalConnections: number;
  totalTcpConnections: number;
  listeningPortsCount: number;
  udpEndpointsCount: number;
  uniqueRemoteHostsCount: number;
  sampleRemoteEndpoints: string[];
  listeningPorts: number[];
}

export interface InterfaceTrafficSample {
  adapterName: string;
  downloadMbps: number;
  uploadMbps: number;
  bytesReceivedInSample: number;
  bytesSentInSample: number;
  sampleDurationMs: number;
}

export interface NetworkAppsSnapshot {
  timestampUtc: string;
  activeInterfaceTraffic?: InterfaceTrafficSample | null;
  totalTcpConnections: number;
  totalEstablished: number;
  totalUdpEndpoints: number;
  apps: NetworkAppUsage[];
  errorMessage?: string | null;
}

// ===== History =====
export interface MeasurementRecord {
  id: string;
  timestampUtc: string;
  label: string;
  tag: string;
  healthScore?: number | null;
  activeIssuesCount?: number | null;
  vpnActive?: boolean | null;
  wifiSsid?: string | null;
  wifiBssid?: string | null;
  wifiBand: WifiBand;
  wifiChannel?: number | null;
  wifiWidthMhz?: number | null;
  wifiRssiDbm?: number | null;
  wifiLinkRxMbps?: number | null;
  wifiLinkTxMbps?: number | null;
  idlePingMs?: number | null;
  loadedPingMs?: number | null;
  bufferbloatIncreaseMs?: number | null;
  bufferbloatGrade?: string | null;
  downloadMbps?: number | null;
  uploadMbps?: number | null;
  dnsFastestServer?: string | null;
  dnsFastestMs?: number | null;
  notes: string;
}

export interface MeasurementDeltaItem {
  metric: string;
  beforeText: string;
  afterText: string;
  deltaText: string;
  improved?: boolean | null;
}

export interface MeasurementComparison {
  before: MeasurementRecord;
  after: MeasurementRecord;
  items: MeasurementDeltaItem[];
  summary: string;
}
