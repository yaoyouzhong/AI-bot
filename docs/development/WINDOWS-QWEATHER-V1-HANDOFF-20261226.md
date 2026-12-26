# Windows 和风天气 v1 迁移交接 · 2026-12-26

## 来源与范围

- Windows 原生工作树：`codex/windows-qweather-v1-1226`，基准 `1b3b5aa28db686ca32d4d072b2ea337cbe083050`。交付身份以此分支对应 Git 提交为准；未推送、安装或发布。
- 「天气设置 → 测试」与后台刷新共用和风服务：实时、逐小时 24 小时、逐日 7 天改用 Weather v1。既有专属 Host、API Key 请求头、Windows 自动定位、手选地区、Geo v2、和风空气质量 v1、Open-Meteo 回退不变。未读取个人天气配置或生产凭据。
- 预报按地点时区解析，保留夏令时与本地跨日；小时降水概率和日夜最大概率换算成百分比，全天雨量只在两时段数值均有效时相加。海平面气压标为 `sea_level`，不与旧站点气压混算趋势；空气质量标准与空值语义保留。
- 当前/逐日预报失败仍走 Open-Meteo；有效天气不会因逐小时、空气请求失败而被丢弃。原有最近一次天气与同地点有效小时预报的缓存逻辑不变。TAB5 / ESP8266 协议与设备请求方式不变；未改 Mac、固件和界面布局。保留现有和风来源标识，未新增逐条服务端归因展示。

参考：[实时天气](https://dev.qweather.com/docs/api/weather/weather-current/)、[小时天气](https://dev.qweather.com/docs/api/weather/weather-hourly-forecast/)、[每日天气](https://dev.qweather.com/docs/api/weather/weather-daily-forecast/)、[实时空气质量](https://dev.qweather.com/docs/api/air-quality/air-current/)、[坐标说明](https://dev.qweather.com/docs/resource/glossary/#坐标)。

## Windows 本机验证与待验

- Windows .NET 8 Release 构建通过，0 错误，3 个既有非天气模块警告。
- `--self-test-weather-forecast` 与 `--self-test-weather-location` 通过：模拟官方 v1 实际服务入口、手选城市、国内自动定位、当地时区与夏令时、零值与单位、和风 AQI 分标准、小时/空气故障、运行时 Open-Meteo 回退，以及既有 TAB5/USB/蓝牙天气线协议和定位回归。
- 独立桌面线协议测试通过：DESKTOP_WIRE_OK ESP=3 TAB5=limits+bulk。守住既有 ESP / TAB5 报文契约。
- 待验收：Windows｜使用现有凭据手工执行「天气设置 → 测试」，确认真实返回和风来源及实时、小时、逐日数据，再观察正常桌面与设备显示。未做真实认证请求、正式安装或真机显示验收。

## 0.6.56 候选承接

后续候选已在「天气设置 → 测试连接」补齐当前、逐日、小时和空气质量返回的和风归因；来源中的名称、完整声明及 URL 不删改，同窗可滚动查看。回退到其他来源不保留错误的和风归因，缓存旧预报时归因随原数据保留。本次没有改变设备协议；[候选验收与设备待核事项](DESKTOP-BRIDGE-0.6.56-CANDIDATE-20261226.md)另记。
