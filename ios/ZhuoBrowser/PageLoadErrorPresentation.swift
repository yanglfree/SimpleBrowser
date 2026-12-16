import Foundation

struct PageLoadErrorPresentation: Equatable {
    let title: String
    let message: String
    let symbolName: String?
    let showsSecurityDetails: Bool

    init?(kind: PageLoadErrorKind) {
        switch kind {
        case .none:
            return nil
        case .offline:
            title = "没有网络连接"
            message = "请检查 Wi-Fi 或蜂窝网络，然后重试"
            symbolName = "wifi.slash"
            showsSecurityDetails = false
        case .timeout:
            title = "连接超时"
            message = "网络较慢或服务器无响应，请稍后重试"
            symbolName = "wifi.slash"
            showsSecurityDetails = false
        case .dns:
            title = "找不到该网站"
            message = "请检查网址是否正确，或确认网络已连接"
            symbolName = "icloud.slash"
            showsSecurityDetails = false
        case .secureConnection:
            title = "无法建立安全连接"
            message = "可能是当前网络异常、代理或 VPN 问题，请检查网络后重试"
            symbolName = "wifi.exclamationmark"
            showsSecurityDetails = false
        case .certificate:
            title = "连接证书异常"
            message = "为保护你的隐私，浏览器不会自动绕过证书错误。"
            symbolName = nil
            showsSecurityDetails = true
        case .crash:
            title = "网页已停止运行"
            message = "页面渲染进程意外退出，请重新加载"
            symbolName = "icloud.slash"
            showsSecurityDetails = false
        case .redirectLoop:
            title = "重定向次数过多"
            message = "该网页重定向次数过多，可尝试清除网站数据后重试"
            symbolName = "arrow.triangle.2.circlepath"
            showsSecurityDetails = false
        case .invalidURL:
            title = "网址无效"
            message = "无法识别该网址，请检查地址拼写后重试"
            symbolName = "link"
            showsSecurityDetails = false
        case .blocked:
            title = "页面加载已被阻止"
            message = "此页面已被内容拦截器或安全策略阻止加载"
            symbolName = "hand.raised"
            showsSecurityDetails = false
        case .authRequired:
            title = "需要身份验证"
            message = "访问此页面需要身份验证，请重新加载并输入凭据"
            symbolName = "person.crop.circle.badge.exclamationmark"
            showsSecurityDetails = false
        case .unknown:
            title = "页面加载失败"
            message = "无法完成页面加载，请稍后重试。"
            symbolName = nil
            showsSecurityDetails = false
        }
    }
}
