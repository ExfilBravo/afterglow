// Makes the .bin files here with OpenRGB's own code (release 1.1, GPL-2.0-or-later), so the tests use its real format.
// Build it against OpenRGB's RGBController.cpp, StringUtils.cpp and nlohmann/json, with LogManager.h's LOG_ macros emptied.
#include "RGBController.h"
#include <cstdio>
#include <cstdlib>
#include <map>
struct Fake : public RGBController { using RGBController::leds; using RGBController::active_mode;
  Fake(std::string n, std::string v, device_type t, std::string loc) { name=n; vendor=v; type=t; location=loc; description=n+" test device"; version="1.0"; serial=""; flags=CONTROLLER_FLAG_LOCAL; active_mode=1; }
  ~Fake(){ Shutdown(); }
  void DeviceUpdateLEDs() override {} void DeviceUpdateZoneLEDs(int) override {} void DeviceUpdateSingleLED(int) override {} void DeviceUpdateMode() override {}
  void M(std::string n, unsigned f, unsigned cm){ mode m; m.name=n; m.value=(int)modes.size()+7; m.flags=f; m.color_mode=cm; m.speed_min=1; m.speed_max=9; m.speed=4; m.brightness_max=100; m.brightness=80; if(cm==MODE_COLORS_MODE_SPECIFIC){m.colors_min=1;m.colors_max=2;m.colors.push_back(0x00112233);} modes.push_back(m); }
  void Usual(){ M("Direct",MODE_FLAG_HAS_PER_LED_COLOR,MODE_COLORS_PER_LED); M("Rainbow Wave",MODE_FLAG_HAS_SPEED|MODE_FLAG_HAS_RANDOM_COLOR,MODE_COLORS_RANDOM); }
  zone& Z(std::string n, zone_type t, unsigned c, unsigned lo, unsigned hi, bool sizable=false){ zone z; z.name=n; z.type=t; z.leds_min=lo; z.leds_max=hi; z.leds_count=c; if(sizable) z.flags|=ZONE_FLAG_MANUALLY_CONFIGURABLE_SIZE; zones.push_back(z); if(t!=ZONE_TYPE_MATRIX) for(unsigned i=0;i<c;i++){ led l; l.name=n+" LED "+std::to_string(i+1); leds.push_back(l);} return zones.back(); }
  void Done(){ SetupColors(); for(size_t i=0;i<colors.size();i++) colors[i]=0x00000A00+(unsigned)i; }
};
static void Keys(Fake&f, std::vector<std::vector<std::string>> rows){
  unsigned w=0; for(auto&r:rows) if(r.size()>w) w=(unsigned)r.size();
  std::vector<unsigned> map(w*rows.size(),0xFFFFFFFF); unsigned n=0;
  for(size_t y=0;y<rows.size();y++) for(size_t x=0;x<rows[y].size();x++) if(rows[y][x]!=""){ map[y*w+x]=n++; led l; l.name="Key: "+rows[y][x]; f.leds.push_back(l);}
  zone& z=f.Z("Keyboard",ZONE_TYPE_MATRIX,n,n,n); z.matrix_map.Set((unsigned)rows.size(),w,map.data()); }
int main(){
  using V=std::vector<std::string>;
  std::vector<V> tkl={
   {"Escape","","F1","F2","F3","F4","","F5","F6","F7","F8","F9","F10","F11","F12","Print Screen","Scroll Lock","Pause/Break"},
   {"`","1","2","3","4","5","6","7","8","9","0","-","=","Backspace","","Insert","Home","Page Up"},
   {"Tab","Q","W","E","R","T","Y","U","I","O","P","[","]","\\ (ANSI)","","Delete","End","Page Down"},
   {"Caps Lock","A","S","D","F","G","H","J","K","L",";","'","","Enter"},
   {"Left Shift","","Z","X","C","V","B","N","M",",",".","/","","Right Shift","","","Up Arrow"},
   {"Left Control","Left Windows","Left Alt","","","","Space","","","","Right Alt","Right Fn","Menu","Right Control","","Left Arrow","Down Arrow","Right Arrow"}};
  std::vector<Fake*> d;
  { auto f=new Fake("Corsair K70 TKL","Corsair",DEVICE_TYPE_KEYBOARD,"HID: \\\\?\\hid#vid_1b1c&pid_1b73&mi_01#7&1"); f->Usual(); Keys(*f,tkl); f->Z("Logo",ZONE_TYPE_SINGLE,1,1,1); d.push_back(f); }
  for(int i=0;i<2;i++){ auto f=new Fake("Corsair Vengeance RGB DDR5","Corsair",DEVICE_TYPE_DRAM,"I2C: SMBus, address 0x1"+std::to_string(9+i)); f->Usual(); f->Z("Corsair DRAM Zone",ZONE_TYPE_LINEAR,10,10,10); d.push_back(f); }
  { auto f=new Fake("MSI GeForce RTX 4070 Gaming X","MSI",DEVICE_TYPE_GPU,"I2C: NVidia, address 0x68"); f->Usual(); f->Z("Light bar",ZONE_TYPE_LINEAR,12,12,12); d.push_back(f); }
  { auto f=new Fake("MSI MPG X670E CARBON WIFI","MSI",DEVICE_TYPE_MOTHERBOARD,"HID: \\\\?\\hid#vid_1462&pid_7d70#8&2"); f->Usual(); f->Z("Onboard LEDs",ZONE_TYPE_LINEAR,6,6,6); f->Z("JRAINBOW1",ZONE_TYPE_LINEAR,0,0,240,true); f->Z("JRAINBOW2",ZONE_TYPE_LINEAR,48,0,240,true); d.push_back(f); }
  { auto f=new Fake("NZXT Kraken X63","NZXT",DEVICE_TYPE_COOLER,"HID: \\\\?\\hid#vid_1e71&pid_2007"); f->Usual(); f->Z("Ring",ZONE_TYPE_LINEAR_LOOP,24,24,24); f->Z("Logo",ZONE_TYPE_SINGLE,1,1,1); d.push_back(f); }
  { auto f=new Fake("Razer DeathAdder V2","Razer",DEVICE_TYPE_MOUSE,"HID: \\\\?\\hid#vid_1532&pid_0084"); f->Usual(); f->Z("Scroll wheel",ZONE_TYPE_SINGLE,1,1,1); f->Z("Logo",ZONE_TYPE_SINGLE,1,1,1); d.push_back(f); }
  { auto f=new Fake("Saves Itself Headset","Test",DEVICE_TYPE_HEADSET,"HID: \\\\?\\hid#vid_9999&pid_0001"); f->M("Static",MODE_FLAG_HAS_PER_LED_COLOR|MODE_FLAG_AUTOMATIC_SAVE,MODE_COLORS_PER_LED); f->M("Breathing",MODE_FLAG_HAS_MODE_SPECIFIC_COLOR,MODE_COLORS_MODE_SPECIFIC); f->Z("Cups",ZONE_TYPE_LINEAR,2,2,2); d.push_back(f); }
  { auto f=new Fake("ASUS PRIME B760M-A AX6 II","ASUS",DEVICE_TYPE_MOTHERBOARD,"HID: \\\\?\\HID#VID_0B05&PID_19AF&MI_02#8&3"); f->Usual(); f->Z("Aura Addressable 1",ZONE_TYPE_LINEAR,60,0,120,true); d.push_back(f); }
  for(auto f:d) f->Done();
  for(unsigned p: {0u,4u,5u}){ char n[40]; sprintf_s(n,"openrgb-v%u.bin",p); FILE*o; fopen_s(&o,n,"wb"); for(auto f:d){ unsigned s=RGBController::GetDeviceDescriptionSize(f,p); std::vector<unsigned char> b(s+16); auto e=RGBController::GetDeviceDescriptionData(b.data(),f,p); unsigned used=(unsigned)(e-b.data()); fwrite(&used,4,1,o); fwrite(b.data(),1,used,o); printf("v%u %s size %u used %u\n",p,f->GetName().c_str(),s,used);} fclose(o);}
  { auto f=new Fake("MSI MPG X670E CARBON WIFI","MSI",DEVICE_TYPE_MOTHERBOARD,"HID: \\\\?\\hid#vid_1462&pid_7d70#8&2"); f->Usual(); f->active_mode=0; f->Z("Onboard LEDs",ZONE_TYPE_LINEAR,6,6,6); f->Z("JRAINBOW1",ZONE_TYPE_LINEAR,20,0,240,true); f->Z("JRAINBOW2",ZONE_TYPE_LINEAR,48,0,240,true); f->Done();
    FILE*o; fopen_s(&o,"openrgb-v5-resized.bin","wb"); unsigned n=RGBController::GetDeviceDescriptionSize(f,5); std::vector<unsigned char> b(n); RGBController::GetDeviceDescriptionData(b.data(),f,5); fwrite(&n,4,1,o); fwrite(b.data(),1,n,o); fclose(o); }
  { // more kinds of keyboards and things on the desk
    std::vector<Fake*> e;
    std::vector<V> full=tkl; V pad[6]={{},{"","Num Lock","Number Pad /","Number Pad *","Number Pad -"},{"","Number Pad 7","Number Pad 8","Number Pad 9","Number Pad +"},{"","Number Pad 4","Number Pad 5","Number Pad 6"},{"","Number Pad 1","Number Pad 2","Number Pad 3","Number Pad Enter"},{"","Number Pad 0","","Number Pad ."}};
    for(int y=0;y<6;y++){ full[y].resize(18); full[y].insert(full[y].end(),pad[y].begin(),pad[y].end()); }
    full[0].resize(23); full[2][13]=""; full[3][12]="#"; full[3][13]="Enter (ISO)"; full[4][1]="\\ (ISO)"; full[0][19]="Media Mute"; full[0][20]="Media Previous"; full[0][21]="Media Play/Pause"; full[0][22]="Media Next";
    { auto f=new Fake("Logitech G915 Wide","Logitech",DEVICE_TYPE_KEYBOARD,"HID: x#vid_046d&pid_c33e"); f->Usual(); Keys(*f,full); e.push_back(f); }
    { auto f=new Fake("Ducky One 2 Mini","Ducky",DEVICE_TYPE_KEYBOARD,"HID: x#vid_04d9&pid_0348"); f->Usual(); Keys(*f,{{"Escape","1","2","3","4","5","6","7","8","9","0","-","=","Backspace"},{"Tab","Q","W","E","R","T","Y","U","I","O","P","[","]","\\ (ANSI)"},{"Caps Lock","A","S","D","F","G","H","J","K","L",";","'","","Enter"},{"Left Shift","Z","X","C","V","B","N","M",",",".","/","","","Right Shift"},{"Left Control","Left Windows","Left Alt","","","Space","","","","","Right Alt","Right Windows","Menu","Right Control"}}); e.push_back(f); }
    { auto f=new Fake("Lenovo Legion 5 Laptop","Lenovo",DEVICE_TYPE_LAPTOP,"HID: x#vid_048d&pid_c965"); f->Usual(); f->Z("Keyboard",ZONE_TYPE_LINEAR,4,4,4); e.push_back(f); }
    { auto f=new Fake("SteelSeries Arctis Pro","SteelSeries",DEVICE_TYPE_HEADSET,"HID: x#vid_1038&pid_1252"); f->Usual(); f->Z("Ear cups",ZONE_TYPE_LINEAR,2,2,2); e.push_back(f); }
    { auto f=new Fake("Razer Firefly V2","Razer",DEVICE_TYPE_MOUSEMAT,"HID: x#vid_1532&pid_0c04"); f->Usual(); f->Z("Edge",ZONE_TYPE_LINEAR,19,19,19); e.push_back(f); }
    { auto f=new Fake("Glorious Model O","Glorious",DEVICE_TYPE_MOUSE,"HID: x#vid_258a&pid_0036"); f->Usual(); f->Z("Edges",ZONE_TYPE_LINEAR,12,12,12); e.push_back(f); }
    { auto f=new Fake("Creative Pebble Speakers","Creative",DEVICE_TYPE_SPEAKER,"HID: x#vid_041e&pid_3283"); f->Usual(); f->Z("Base",ZONE_TYPE_LINEAR,8,8,8); e.push_back(f); }
    for(int i=0;i<4;i++){ auto f=new Fake("Kingston Fury Beast DDR4","Kingston",DEVICE_TYPE_DRAM,"I2C: SMBus, address 0x6"+std::to_string(i)); f->Usual(); f->Z("DRAM",ZONE_TYPE_LINEAR,5,5,5); e.push_back(f); }
    { auto f=new Fake("Lian Li Uni Hub","Lian Li",DEVICE_TYPE_COOLER,"HID: x#vid_0cf2&pid_a100"); f->Usual(); f->Z("Channel 1",ZONE_TYPE_LINEAR,48,0,64,true); f->Z("Channel 2",ZONE_TYPE_LINEAR,32,0,64,true); e.push_back(f); }
    FILE*o; fopen_s(&o,"openrgb-v5-more.bin","wb"); for(auto f:e){ f->Done(); unsigned n=RGBController::GetDeviceDescriptionSize(f,5); std::vector<unsigned char> b(n); RGBController::GetDeviceDescriptionData(b.data(),f,5); fwrite(&n,4,1,o); fwrite(b.data(),1,n,o);} fclose(o); }
  fflush(stdout); _Exit(0);
}
