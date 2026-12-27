import { expect, test, type Page } from '@playwright/test';

const adminUsername = process.env.UAMS_ADMIN_USERNAME ?? 'admin';
const adminPassword = process.env.UAMS_ADMIN_PASSWORD ?? 'Admin@12345';

async function login(page: Page, username: string, password: string) {
  await page.goto('/login');
  await page.locator('#username').fill(username);
  await page.locator('#password').fill(password);
  await Promise.all([
    page.waitForURL(/\/app\/activities/),
    page.locator('#loginBtn').click(),
  ]);
  await expect(page.getByRole('heading', { name: 'فعالیت‌ها', exact: true })).toBeVisible();
}

test.describe.serial('UAMS Persian browser journeys', () => {
  test('ورود مدیر، ناوبری راست‌به‌چپ و ذخیره تنظیمات', async ({ page }) => {
    await page.goto('/login');
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
    await expect(page.locator('#loginForm')).toBeVisible();
    await expect(page.locator('#brandOrg')).not.toBeEmpty();
    await login(page, adminUsername, adminPassword);
    await expect(page.locator('.org-name')).toBeVisible();
    await expect(page.locator('.side-menu').getByText('تنظیمات', { exact: true })).toBeVisible();
    await expect(page.locator('.my-activity-grid')).toContainText('مدیریت کاربران');

    await page.locator('.side-menu').getByText('کاربران', { exact: true }).click();
    await expect(page).toHaveURL(/\/app\/users$/);
    await expect(page.getByRole('heading', { name: 'کاربران', exact: true })).toBeVisible();
    await page.locator('.side-menu').getByText('گروه‌ها', { exact: true }).click();
    await expect(page.getByRole('heading', { name: 'گروه‌ها', exact: true })).toBeVisible();
    await page.locator('.side-menu').getByText('نقش‌ها', { exact: true }).click();
    await expect(page.getByRole('heading', { name: 'نقش‌ها', exact: true })).toBeVisible();
    await page.locator('.side-menu').getByText('مدیران', { exact: true }).click();
    await expect(page.getByRole('heading', { name: 'مدیران زیرسامانه‌ها', exact: true })).toBeVisible();

    await page.locator('.side-menu').getByText('تنظیمات', { exact: true }).click();
    await expect(page).toHaveURL(/\/app\/settings$/);
    await expect(page.getByRole('heading', { name: /تنظیمات سازمان و سیاست‌های امنیتی/ })).toBeVisible();
    await expect(page.locator('#organizationName')).not.toHaveValue('');
    const saveResponse = page.waitForResponse((response) => response.url().endsWith('/api/v1/settings') && response.request().method() === 'PUT');
    await page.getByRole('button', { name: 'ذخیره تنظیمات' }).click();
    expect((await saveResponse).status()).toBe(200);
    await expect(page.locator('.ant-message')).toContainText('تنظیمات ثبت شد');
  });

  test('ایجاد کاربر و اعطای دسترسی از UI، ورود کاربر، و ابطال زنده نشست توسط مدیر', async ({ browser }) => {
    const adminContext = await browser.newContext();
    const adminPage = await adminContext.newPage();
    await login(adminPage, adminUsername, adminPassword);
    const username = 'e2euser' + Date.now().toString().slice(-7);
    const displayName = 'کاربر آزمایشی ' + username.slice(-4);
    const password = 'E2ePass@123';

    await adminPage.locator('.side-menu').getByText('کاربران', { exact: true }).click();
    await expect(adminPage.getByRole('heading', { name: 'کاربران', exact: true })).toBeVisible();
    await adminPage.getByRole('button', { name: 'ایجاد کاربر' }).click();
    const modal = adminPage.locator('.ant-modal').filter({ hasText: 'ایجاد حساب کاربری' });
    await expect(modal).toBeVisible();
    await modal.locator('#username').fill(username);
    await modal.locator('#displayName').fill(displayName);
    await modal.locator('#password').fill(password);
    await modal.locator('#confirmPassword').fill(password);
    const createResponse = adminPage.waitForResponse((response) => response.url().endsWith('/api/v1/users') && response.request().method() === 'POST');
    await modal.getByRole('button', { name: 'ایجاد حساب', exact: true }).click();
    expect((await createResponse).status()).toBe(201);
    await expect(adminPage.locator('.ant-message')).toContainText('حساب کاربری با موفقیت ایجاد شد');
    await expect(adminPage.locator('.ant-table-tbody')).toContainText(username);

    // Grant the root UAMS activity with descendants: this includes the protected Login activity.
    await adminPage.locator('.side-menu').getByText('فعالیت‌ها', { exact: true }).click();
    await expect(adminPage.getByRole('heading', { name: 'فعالیت‌ها', exact: true })).toBeVisible();
    await expect(adminPage.locator('.tree-panel .ant-tree')).toBeVisible();
    await adminPage.locator('.tree-panel .ant-tree').getByText('سامانه مدیریت دسترسی کاربران', { exact: true }).click();
    await expect(adminPage.locator('.activity-detail-title')).toHaveText('سامانه مدیریت دسترسی کاربران');
    await adminPage.getByRole('tab', { name: 'کاربران', exact: true }).click();
    await adminPage.locator('button').filter({ hasText: 'اعطای دسترسی' }).click();
    const grantModal = adminPage.locator('.ant-modal').filter({ hasText: 'اعطای دسترسی «سامانه مدیریت دسترسی کاربران»' });
    await expect(grantModal).toBeVisible();
    await grantModal.locator('.ant-select').click();
    await adminPage.locator('.ant-select-item-option').filter({ hasText: username }).click();
    await adminPage.keyboard.press('Escape');
    await grantModal.getByText('این دسترسی شامل همه زیرمجموعه‌های فعالیت نیز باشد').click();
    const grantResponse = adminPage.waitForResponse((response) => response.url().includes('/users/grant') && response.request().method() === 'POST');
    await grantModal.getByRole('button', { name: 'اعطا', exact: true }).click();
    expect((await grantResponse).status()).toBe(200);
    await expect(adminPage.locator('.ant-message')).toContainText('دسترسی با موفقیت اعطا شد');

    // A second browser context logs in as the new user and receives a live SignalR revocation.
    const userContext = await browser.newContext();
    const userPage = await userContext.newPage();
    await login(userPage, username, password);
    await expect(userPage.locator('.side-menu').getByText('نشست‌های فعال', { exact: true })).toBeVisible();
    await expect(userPage.locator('.side-menu').getByText('تنظیمات', { exact: true })).toHaveCount(0);
    await userPage.waitForTimeout(1500); // let the SignalR hub connection join the session group

    await adminPage.locator('.side-menu').getByText('نشست‌های فعال', { exact: true }).click();
    await expect(adminPage.getByRole('heading', { name: 'نشست‌های فعال', exact: true })).toBeVisible();
    const row = adminPage.locator('.ant-table-tbody tr').filter({ hasText: username });
    await expect(row).toHaveCount(1);
    await row.locator('.ant-checkbox-input').check({ force: true });
    await expect(adminPage.getByRole('button', { name: 'خاتمه نشست (1)' })).toBeEnabled();
    await adminPage.getByRole('button', { name: 'خاتمه نشست (1)' }).click();
    const confirm = adminPage.locator('.ant-modal-confirm').filter({ hasText: 'خاتمه نشست‌های انتخاب‌شده' });
    await expect(confirm).toBeVisible();
    const terminateResponse = adminPage.waitForResponse((response) => response.url().endsWith('/api/v1/sessions/terminate') && response.request().method() === 'POST');
    await confirm.getByRole('button', { name: 'خاتمه نشست', exact: true }).click();
    expect((await terminateResponse).status()).toBe(200);
    await expect(userPage).toHaveURL(/\/login\?reason=session-ended/);
    await expect(userPage.locator('#notice')).toContainText('پایان نشست کاربری');
    await userContext.close();
    await adminContext.close();
  });

  test('گزارش‌ها فقط پس از «نمایش گزارش» نتیجه می‌دهند و بررسی صحت کار می‌کند', async ({ page }) => {
    await login(page, adminUsername, adminPassword);
    await page.locator('.side-menu').getByText('گزارش‌ها', { exact: true }).click();
    await expect(page).toHaveURL(/\/app\/reports$/);
    await expect(page.getByRole('heading', { name: 'گزارش‌ها و ممیزی', exact: true })).toBeVisible();
    await expect(page.locator('.report-tabs .ant-table-tbody tr.ant-table-row')).toHaveCount(0);
    await expect(page.locator('.report-tabs')).toContainText('هنوز گزارشی اجرا نشده است');
    const reportResponse = page.waitForResponse((response) => response.url().includes('/api/v1/reports/login') && response.request().method() === 'GET');
    await page.locator('button').filter({ hasText: 'نمایش گزارش' }).first().click();
    expect((await reportResponse).status()).toBe(200);
    await expect(page.locator('.report-tabs .ant-table-tbody tr.ant-table-row').first()).toContainText('admin');
    await page.locator('button').filter({ hasText: 'بررسی صحت تاریخچه' }).first().click();
    const modal = page.locator('.ant-modal-confirm').filter({ hasText: 'بررسی صحت سوابق' });
    await expect(modal).toBeVisible();
    await expect(modal).toContainText('مغایرتی در سوابق یافت نشد');
    await modal.getByRole('button', { name: 'بستن', exact: true }).click();
  });
});
