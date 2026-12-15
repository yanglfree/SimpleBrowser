import XCTest
@testable import ZhuoBrowser

final class ProModelsTests: XCTestCase {
    func testCatalogMapsOnlyKnownProducts() {
        XCTAssertEqual(ProCatalog.plan(for: ProCatalog.monthlyProductID), .monthly)
        XCTAssertEqual(ProCatalog.plan(for: ProCatalog.yearlyProductID), .yearly)
        XCTAssertEqual(ProCatalog.plan(for: ProCatalog.lifetimeProductID), .lifetime)
        XCTAssertNil(ProCatalog.plan(for: "unknown"))
    }

    func testEntitlementRequiresMatchingServerScopeProductAndExpiry() {
        let now: TimeInterval = 2_000_000
        XCTAssertTrue(entitlement(plan: .yearly, expiresAt: now + 1).isCurrentlyActive(nowMilliseconds: now))
        XCTAssertFalse(entitlement(plan: .monthly, expiresAt: now + 1).isCurrentlyActive(nowMilliseconds: now))
        XCTAssertFalse(entitlement(plan: .yearly, expiresAt: now).isCurrentlyActive(nowMilliseconds: now))
        XCTAssertTrue(entitlement(plan: .lifetime, productID: ProCatalog.lifetimeProductID, expiresAt: 0).isCurrentlyActive(nowMilliseconds: now))
    }

    func testCachedEntitlementMustBeFreshAndActive() {
        let now: TimeInterval = 10_000_000_000
        XCTAssertTrue(ProEntitlementPolicy.canUseCached(
            entitlement(expiresAt: now + 10_000, verifiedAt: now - 1_000),
            nowMilliseconds: now
        ))
        XCTAssertFalse(ProEntitlementPolicy.canUseCached(
            entitlement(
                expiresAt: now + 10_000,
                verifiedAt: now - ProEntitlementPolicy.cacheLifetimeMilliseconds - 1
            ),
            nowMilliseconds: now
        ))
    }

    func testPaywallDefaultsToYearlyAndResetsConsentWhenPlanChanges() {
        let products = [
            ProProduct(id: ProCatalog.monthlyProductID, plan: .monthly, displayPrice: "¥8"),
            ProProduct(id: ProCatalog.yearlyProductID, plan: .yearly, displayPrice: "¥68"),
            ProProduct(id: ProCatalog.lifetimeProductID, plan: .lifetime, displayPrice: "¥99")
        ]
        var selection = ProPaywallSelection(products: products)
        XCTAssertEqual(selection.productID, ProCatalog.yearlyProductID)
        XCTAssertFalse(selection.canPurchase)

        selection.setAcceptedTerms(true)
        XCTAssertTrue(selection.canPurchase)
        selection.select(ProCatalog.monthlyProductID, products: products)

        XCTAssertEqual(selection.productID, ProCatalog.monthlyProductID)
        XCTAssertFalse(selection.hasAcceptedTerms)
        XCTAssertFalse(selection.canPurchase)
    }

    func testCloudEntitlementAccountChangeAppliesOnLoginAndClearsOnlyCloudOnLogout() {
        let now: TimeInterval = 10_000_000_000
        let cloudEnt = ProEntitlement(
            active: true,
            scope: "pro",
            plan: .yearly,
            productID: ProCatalog.yearlyProductID,
            expiresAt: now + 60_000,
            source: "cloud_harmony",
            verifiedAt: now
        )
        let localEnt = entitlement(
            plan: .monthly,
            productID: ProCatalog.monthlyProductID,
            expiresAt: now + 60_000,
            verifiedAt: now
        )

        // Login with cloud entitlement immediately grants Pro
        let loggedInResolved = ProEntitlementPolicy.resolveAccountChange(
            current: nil,
            cloudEntitlement: cloudEnt,
            isLoggedIn: true,
            nowMilliseconds: now
        )
        XCTAssertEqual(loggedInResolved, cloudEnt)
        XCTAssertTrue(ProEntitlementPolicy.canUseCached(loggedInResolved, nowMilliseconds: now))

        // Logout clears cloud_* entitlement
        let loggedOutCloud = ProEntitlementPolicy.resolveAccountChange(
            current: cloudEnt,
            cloudEntitlement: nil,
            isLoggedIn: false,
            nowMilliseconds: now
        )
        XCTAssertNil(loggedOutCloud)

        // Logout preserves active local App Store entitlement
        let loggedOutLocal = ProEntitlementPolicy.resolveAccountChange(
            current: localEnt,
            cloudEntitlement: nil,
            isLoggedIn: false,
            nowMilliseconds: now
        )
        XCTAssertEqual(loggedOutLocal, localEnt)

        // Active local entitlement is preserved even if logged-in account has cloud entitlement
        let loggedInLocal = ProEntitlementPolicy.resolveAccountChange(
            current: localEnt,
            cloudEntitlement: cloudEnt,
            isLoggedIn: true,
            nowMilliseconds: now
        )
        XCTAssertEqual(loggedInLocal, localEnt)
    }

    @MainActor
    func testProBillingServiceRefreshForAccountChangeAndStaleCacheTTL() {
        let key = "pro-billing-test-\(UUID().uuidString)"
        defer { UserDefaults.standard.removeObject(forKey: key) }
        let service = ProBillingService(observeAccount: false, cacheKey: key)
        let nowMs = Date().timeIntervalSince1970 * 1_000
        let cloudEnt = ProEntitlement(
            active: true,
            scope: "pro",
            plan: .yearly,
            productID: ProCatalog.yearlyProductID,
            expiresAt: nowMs + 60_000,
            source: "cloud_sync",
            verifiedAt: nowMs
        )

        service.refreshEntitlementForAccountChange(
            isLoggedIn: true,
            cloudEntitlement: cloudEnt,
            nowMilliseconds: nowMs
        )
        XCTAssertTrue(service.isPro)

        service.refreshEntitlementForAccountChange(
            isLoggedIn: false,
            cloudEntitlement: nil,
            nowMilliseconds: nowMs
        )
        XCTAssertFalse(service.isPro)

        let staleCloudEnt = ProEntitlement(
            active: true,
            scope: "pro",
            plan: .yearly,
            productID: ProCatalog.yearlyProductID,
            expiresAt: nowMs + 60_000,
            source: "cloud_sync",
            verifiedAt: nowMs - ProEntitlementPolicy.cacheLifetimeMilliseconds - 10_000
        )
        service.refreshEntitlementForAccountChange(
            isLoggedIn: true,
            cloudEntitlement: staleCloudEnt,
            nowMilliseconds: nowMs
        )
        XCTAssertFalse(service.isPro)
    }

    private func entitlement(
        plan: ProPlan = .yearly,
        productID: String = ProCatalog.yearlyProductID,
        expiresAt: TimeInterval,
        verifiedAt: TimeInterval = 1
    ) -> ProEntitlement {
        ProEntitlement(
            active: true,
            scope: "pro",
            plan: plan,
            productID: productID,
            expiresAt: expiresAt,
            source: "app_store",
            verifiedAt: verifiedAt
        )
    }
}
