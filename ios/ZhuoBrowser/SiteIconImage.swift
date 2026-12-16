import ImageIO
import SwiftUI
import UIKit

enum SiteIconImage {
    static func decode(_ data: Data, maximumPixelSize: CGFloat = 128) -> UIImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let image = CGImageSourceCreateThumbnailAtIndex(
                source,
                0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true,
                    kCGImageSourceCreateThumbnailWithTransform: true,
                    kCGImageSourceThumbnailMaxPixelSize: Int(maximumPixelSize),
                ] as CFDictionary
            )
        else {
            return nil
        }
        return UIImage(cgImage: image)
    }
}

struct SiteIconThumbnail: View {
    let image: UIImage
    let size: CGFloat
    var cornerRadius: CGFloat = 4
    var background: Color = .clear
    var contentMode: ContentMode = .fit

    var body: some View {
        Image(uiImage: image)
            .resizable()
            .aspectRatio(contentMode: contentMode)
            .frame(width: size, height: size)
            .background(background, in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .accessibilityHidden(true)
    }
}
