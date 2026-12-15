self.addEventListener("push",event=>{
  if (!event.data) return;
  const {id,title,path}=event.data.json();
  const url=["/messages","/orders","/groups","/merchant","/rides","/deliveries"].includes(path)?path:"/messages";
  event.waitUntil(self.registration.showNotification("Grab · "+title,{
    body:"Open the app to view your booking.",tag:"booking-"+id,data:{url}
  }));
});
self.addEventListener("notificationclick",event=>{
  event.notification.close();
  event.waitUntil(self.clients.openWindow(event.notification.data.url));
});
