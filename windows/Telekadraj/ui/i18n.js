const TEXT = {
  tr: {
    obs: "OBS'e nasıl eklenir?", add: 'Telefon ekle', back: 'Kameraya dön', ok: 'Tamam',
    pairTitle: 'Telefonunu kamera yapmak için kodu okut',
    step1: 'Telefonun bu bilgisayarla aynı Wi-Fi ağında olsun.',
    step2: 'Android: Telekadraj uygulamasıyla okut. iPhone: Kamera uygulamasıyla okut.',
    step3: 'iPhone “Bağlantı gizli değil” uyarısı gösterirse: Ayrıntıları göster → bu web sitesini ziyaret et.',
    trouble: 'Bağlanmıyor mu?', network: 'Ağ',
    troubleText: 'Misafir Wi-Fi ve VPN bağlantıyı engeller. En düşük gecikme için USB kablosunu tak ve telefonda USB internet paylaşımını (iPhone: Kişisel Erişim Noktası) aç, sonra aşağıdan o ağı seç.',
    noNet: 'Ağ bağlantısı yok. Bilgisayarı Wi-Fi veya kabloyla ağa bağla.',
    lens: 'Kamera', zoom: 'Yakınlaştırma', light: 'Parlaklık', picture: 'Görüntü', rotate: 'Döndür', mirror: 'Aynala',
    extras: 'Telefon', torch: 'Flaş', mic: 'Mikrofon', quality: 'Kalite', forget: 'Bu telefonu unut',
    forgetAsk: 'Telefon bağlantısı kesilsin ve eşleşme silinsin mi?', delay: 'gecikme', hot: 'Telefon ısındı', reconnecting: 'Yeniden bağlanıyor…', camera: 'Kamera',
    obsTitle: "OBS'e ekle", obs1: "OBS'i aç. Telekadraj kurulurken açıktıysa kapatıp yeniden aç.", obs2: 'Kaynaklar → + → Telekadraj seç.', obs3: 'Birden fazla telefon varsa kaynağın özelliklerinden kamera numarasını seç.',
    syncTitle: 'Ses ile görüntü aynı anda olsun',
    sync: 'Otomatik. Telekadraj kaynağı, telefonun sesini ve bilgisayara takılı mikrofonu görüntüyle eşitler. Elle girdiğin ofsete dokunmaz. Kapatmak için kaynağın özelliklerine bak.',
    otherTitle: 'Zoom, Discord, Teams, tarayıcı', otherText: 'Kamera ayarından “Telekadraj 1” seç. Bu listede ilk iki telefon görünür; OBS dördünü de kullanabilir.',
  },
  en: {
    obs: 'How to add to OBS', add: 'Add phone', back: 'Back to camera', ok: 'OK',
    pairTitle: 'Scan the code to turn your phone into a camera',
    step1: 'Connect the phone to the same Wi-Fi as this PC.',
    step2: 'Android: scan with the Telekadraj app. iPhone: scan with the Camera app.',
    step3: 'If iPhone says “This Connection Is Not Private”: Show Details → visit this website.',
    trouble: 'Not connecting?', network: 'Network',
    troubleText: 'Guest Wi-Fi and VPNs block the connection. For the lowest delay plug in a USB cable, turn on USB tethering (iPhone: Personal Hotspot) and pick that network below.',
    noNet: 'No network. Connect this PC to Wi-Fi or Ethernet.',
    lens: 'Camera', zoom: 'Zoom', light: 'Brightness', picture: 'Picture', rotate: 'Rotate', mirror: 'Mirror',
    extras: 'Phone', torch: 'Light', mic: 'Microphone', quality: 'Quality', forget: 'Forget this phone',
    forgetAsk: 'Disconnect this phone and remove its pairing?', delay: 'delay', hot: 'Phone is hot', reconnecting: 'Reconnecting…', camera: 'Camera',
    obsTitle: 'Add to OBS', obs1: 'Open OBS. If it was open while Telekadraj was installed, restart it.', obs2: 'Sources → + → Telekadraj.', obs3: 'With several phones, pick the camera number in the source properties.',
    syncTitle: 'Keep sound and picture together',
    sync: 'Automatic. The Telekadraj source lines up the phone sound and PC microphones with the picture. Offsets you set yourself are left alone. You can turn it off in the source properties.',
    otherTitle: 'Zoom, Discord, Teams, browsers', otherText: 'Choose “Telekadraj 1” in the camera settings. The first two phones appear there; OBS can use all four.',
  },
};
const T = navigator.language.startsWith('tr') ? TEXT.tr : TEXT.en;
document.documentElement.lang = T === TEXT.tr ? 'tr' : 'en';
for (const e of document.querySelectorAll('[data-i]')) e.textContent = T[e.dataset.i];
