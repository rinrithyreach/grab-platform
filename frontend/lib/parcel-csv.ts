import type { ParcelRequest } from "./api";

export const sampleCSV =
  'name,phone,address,latitude,longitude,kg,description\nDara,012345678,"House 9, Street 21",11.5636,104.9312,1.2,Books\n';
export function parseParcels(
  text: string,
  pickup: Pick<
    ParcelRequest,
    "pickupName" | "pickupPhone" | "pickupAddress" | "pickupLatitude" | "pickupLongitude"
  >,
): ParcelRequest[] {
  const rows = text.trim().split(/\r?\n/);
  if (rows.shift()?.trim() !== sampleCSV.split("\n")[0] || rows.length < 1 || rows.length > 8)
    throw Error("Use the template header and 1 to 8 rows.");
  return rows.map((row, index) => {
    let quoted = false;
    const fields = [""];
    for (let i = 0; i < row.length; i++) {
      const c = row[i];
      if (c === '"') {
        if (quoted && row[i + 1] === '"') {
          fields[fields.length - 1] += '"';
          i++;
        } else quoted = !quoted;
      } else if (c === "," && !quoted) fields.push("");
      else fields[fields.length - 1] += c;
    }
    const [recipientName, recipientPhone, address, latitude, longitude, kg, description] = fields.map((f) =>
      f.trim(),
    );
    if (
      quoted ||
      fields.length !== 7 ||
      fields.some((x) => !x.trim()) ||
      ![latitude, longitude, kg].every((x) => Number.isFinite(+x)) ||
      Math.abs(+latitude) > 90 ||
      Math.abs(+longitude) > 180 ||
      +kg <= 0 ||
      +kg > 10
    )
      throw Error("Review row " + (index + 2) + ".");
    return {
      ...pickup,
      serviceType: "Instant",
      vehicleType: "Motorcycle",
      insuranceTier: "Basic",
      scheduledPickupAt: null,
      requireDeliveryPin: true,
      prohibitedItemsAcknowledged: false,
      stops: [
        {
          recipientName,
          recipientPhone,
          address,
          description,
          latitude: +latitude,
          longitude: +longitude,
          weightKg: +kg,
          parcelSize: +kg > 3 ? "Medium" : "Small",
          codAmount: 0,
        },
      ],
    };
  });
}
