import assert from "node:assert/strict";
import test from "node:test";
import { loadLib } from "./load-lib.mjs";

test("checkout retries reuse a key after lost responses and rotate it after success", async t => {
  const { createApiClient } = await loadLib("api");
  const api = createApiClient("http://localhost:5000");
  const attempts=[];
  t.mock.method(globalThis,"fetch", async (_url,init)=>{
    attempts.push(init.headers["Idempotency-Key"]);
    if (attempts.length===1) throw new TypeError("Lost connection");
    return Response.json({id:"confirmation"},{status:201});
  });
  const request={merchantId:"shop",items:[{listingId:"item",quantity:1}],paymentMethod:"Wallet"};
  await assert.rejects(api.placeOrder(request),/Lost connection/);
  await api.placeOrder({...request});
  await api.placeOrder(request);
  assert.ok(attempts[0]);
  assert.equal(attempts[0],attempts[1]);
  assert.notEqual(attempts[1],attempts[2]);
});

test("a variant keeps its own quantity, price and stock across a cart refresh",async ()=>{
  const old=globalThis.window;
  const storage=new Map();
  const context=new EventTarget();
  context.localStorage={getItem:key=>storage.get(key)??null,setItem:(k,v)=>storage.set(k,v),removeItem:key=>storage.delete(key)};
  globalThis.window=context;
  try {
    const lib=await loadLib("partner-cart","brand","local-store");
    const item={id:"rice",title:"Rice",price:3,imageUrl:"",stock:10,merchant:{id:"shop",businessName:"Restaurant"}};
    assert.ok(lib.putPartnerItem(item));
    assert.ok(lib.putPartnerItem({...item,id:"rice:large",price:5,stock:2},2));
    lib.refreshPartnerCart("shop","Restaurant",[{...item,choices:[{name:"Large",id:"large",price:6,stock:2}]}]);
    assert.deepEqual(lib.partnerCart().lines.map(x=>[x.title,x.price,x.qty]),[["Rice",3,1],["Rice · Large",6,2]]);
    assert.equal(lib.refreshPartnerCart("shop","Restaurant",[item]),1);
    assert.equal(lib.partnerCart().lines[0].listingId,"rice");
    // Customized lines stay separate but reserve from the same variant.
    const large = { ...item, stock: 2, id: "rice:large" };
    assert.ok(lib.putPartnerItem({ ...large, id: "rice:large+egg" }));
    assert.ok(lib.putPartnerItem(large));
    assert.equal(lib.putPartnerItem({ ...large, id: "rice:large+sauce" }), false);
    lib.setPartnerQty("rice:large", 2);
    assert.equal(lib.partnerCart().lines[2].qty, 1);
    const variant = { ...item, choices: [{name:"Large",id:"large",price:6,stock:2}] };
    lib.refreshPartnerCart("shop","Restaurant",[{...variant,addOns:[{id:"egg",name:"Egg",price:0.5}]}]);
    const customized = lib.partnerCart().lines[1];
    assert.equal(customized.title, "Rice · Large · Egg");
    assert.equal(customized.price, 6.5);
    assert.deepEqual(lib.partnerOrderItem(customized), { listingId:"rice", choiceId:"large", addOnIds:["egg"], quantity:1 });
    assert.equal(lib.refreshPartnerCart("shop","Restaurant",[variant]),1);
    assert.equal(lib.partnerCart().lines[1].listingId, "rice:large");
  } finally {globalThis.window=old;}
});
