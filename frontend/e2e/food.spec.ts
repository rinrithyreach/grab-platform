import { expect, test, type Page } from "@playwright/test";
import { GOLDEN_NOODLE } from "./helpers";

/** The restaurant cards (product cards further down the page also name their restaurant). */
const stores = (page: Page) => page.getByRole("list", { name: "Restaurants" });

test("the Food page lists the restaurants from the database, filters them and opens a menu", async ({ page }) => {
  await page.goto("/food");
  const noodles = stores(page).getByRole("link", { name: /Golden Noodle House/ });
  await expect(noodles).toBeVisible();
  await expect(noodles).toContainText("20% off your first order");
  await expect(stores(page).getByRole("link", { name: /Rice & Co\./ })).toContainText("Free delivery");

  const categories = page.getByRole("group", { name: "Restaurant categories" });
  await categories.getByRole("button", { name: "Pizza", exact: true }).click();
  await expect(stores(page).getByRole("link", { name: /Pizza Lab/ })).toBeVisible();
  await expect(noodles).toHaveCount(0);
  await categories.getByRole("button", { name: "All", exact: true }).click();

  await noodles.click();
  await expect(page).toHaveURL(new RegExp(`/partners/${GOLDEN_NOODLE}$`));
  await expect(page.getByRole("heading", { name: "Beef Noodle Soup" })).toBeVisible();
});

test("a home page category link pre-selects that category", async ({ page }) => {
  await page.goto("/food?category=Desserts%20%26%20Drinks");
  await expect(stores(page).getByRole("link", { name: /The Sweet Spot/ })).toContainText("Buy 2, get 1 free");
  await expect(stores(page).getByRole("link", { name: /Burger Yard/ })).toHaveCount(0);
});

test("old restaurant links open the database storefront", async ({ page }) => {
  await page.goto("/store/golden-noodle");
  await expect(page).toHaveURL(new RegExp(`/partners/${GOLDEN_NOODLE}$`));
  await expect(page.getByRole("heading", { name: "Iced Lemon Tea" })).toBeVisible();
});

test("a guest adds a seeded dish to the cart", async ({ page }) => {
  await page.goto(`/partners/${GOLDEN_NOODLE}`);
  await page.getByRole("button", { name: "Add Iced Lemon Tea" }).click();
  const cart = page.getByRole("link", { name: /View cart/ });
  await expect(cart).toContainText("Golden Noodle House");
  await cart.click();
  await expect(page).toHaveURL(/\/cart$/);
  await expect(page.getByText("Iced Lemon Tea").first()).toBeVisible();
});
