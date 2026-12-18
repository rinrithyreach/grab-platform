import { expect, type APIRequestContext, type Page } from "@playwright/test";
import { randomInt } from "node:crypto";

/** A new customer each time: a random Cambodian mobile number and a 16-character password. */
export function newCustomer() {
  const prefixes = ["12", "15", "17", "77", "88", "97", "98"];
  return { phone: `0${prefixes[randomInt(prefixes.length)]}${randomInt(100000, 1000000)}`, password: `E2e-${randomInt(1e11, 1e12 - 1)}` };
}

export async function registerInBrowser(page: Page, customer = newCustomer()) {
  await page.goto("/register");
  await enterCredentials(page, customer);
  await page.getByRole("button", { name: "Sign up" }).click();
  await expect(page).not.toHaveURL(/\/register/);
  return customer;
}

export async function signInInBrowser(page: Page, customer: { phone: string; password: string }) {
  await page.goto("/login");
  await enterCredentials(page, customer);
  await page.locator("form").getByRole("button", { name: "Log in" }).click();
  await expect(page).not.toHaveURL(/\/login/);
}

async function enterCredentials(page: Page, customer: { phone: string; password: string }) {
  const phone = page.locator('input[name="phoneNumber"]');
  await phone.click();
  await phone.pressSequentially(customer.phone);
  await page.locator('input[name="password"]').fill(customer.password);
  await expect(phone).toHaveValue(customer.phone);
}

/** Registers through the API (same proxy as the browser) and returns a bearer token for further API calls. */
export async function registerByApi(request: APIRequestContext, customer = newCustomer()) {
  const response = await request.post("/backend/api/auth/register", { data: { phoneNumber: customer.phone, password: customer.password } });
  expect(response.status(), await response.text()).toBe(201);
  const { accessToken, user } = await response.json() as { accessToken: string; user: { id: string } };
  return { ...customer, token: accessToken, id: user.id };
}

/** IDs fixed by backend/Services/SampleCatalog.cs. */
export const GOLDEN_NOODLE = "0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a01";
