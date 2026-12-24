(() => {
  'use strict';

  // This catalog is the only content indexed by the browser. Article IDs also identify pages on the server.
  const articles = {
    pc: {
      icon: 'monitor', group: 'devices', related: ['laptop', 'gallery', 'equipment'],
      ru: ['Стационарный ПК', 'Рабочий стол Lagoon OS, питание и подключение камеры.', 'компьютер консоль пк рабочий стол меню 256 оформление тема обои фон цвет акцент значки анимация набор файлы lagoon drive папки документы виджет новости курс часы звуки', [
        ['Получить стационарный ПК', 'Закажите компьютер за 50 000 кредитов в разделе «Сервис» каталога карго. Распакуйте доставленный комплект мультитулом и обеспечьте питание.'],
        ['Открыть Lagoon OS', 'Подойдите к включённому компьютеру и взаимодействуйте с ним. Приложения открываются с рабочего стола и из меню Lagoon OS в левом нижнем углу.'],
        ['Управлять окнами', 'Перетащите окно за заголовок. В правом верхнем углу находятся кнопки сворачивания, разворачивания и закрытия. Чтобы восстановить свёрнутое окно, нажмите на него в нижней панели.'],
        ['Открыть файлы без сети', 'В «Файлах» выберите «На устройстве». Нажмите на имя файла для просмотра. Рядом доступны переименование и удаление. Чтобы скопировать снимок или ролик, приложите камеру к компьютеру и откройте «Подключённую камеру». Оригинал останется на камере.'],
        ['Открыть личные файлы', 'При наличии связи откройте «Файлы». Lagoon Drive открывает папки владельца личной карточки на любом ПК. Переносите фото, видео, заметки и обои, создавайте документы и шаблоны. Лимит облачных заметок виден над списком файлов. Существующую заметку можно открыть и отредактировать после уменьшения квоты. Если места больше нет, файлы можно открыть, скопировать на устройство или удалить.'],
        ['Дать доступ к файлу или папке', 'В меню файла создайте ссылку или отзовите её. Для папки выберите «Доступ организации» и назначьте чтение либо чтение с добавлением файлов. Доступные папки перечислены во вкладке «Общие папки».'],
        ['Открыть выставку', 'В приложении «Файлы» откройте «Выставка». Если доступно размещение, во вкладке «Мои публикации» выберите открытый пост Twinker с фотографией. Карточка выставки открывает исходную публикацию.'],
        ['Поставить рамку или телевизор в квартире', 'Закажите комплект в квартирном каталоге и примените его к стене в своей квартире. В рамке выберите фото из Lagoon Drive. На телевизоре откройте DeepTube или добавьте ссылки на опубликованные ролики в музыкальную подборку. Гости могут смотреть, управляет подборками хозяин.'],
        ['Настроить виджеты и звуки', 'Откройте «Виджеты», добавьте часы, курсы DeepTrade, новости, фоторамку, публичную ленту Twinker, календарь, заметки или галерею. Можно добавить несколько виджетов одного вида. Для рамки выберите фотографию в Lagoon Drive. Здесь же можно прослушать и выбрать звуки запуска и выключения. Настройки связи открываются через значок сети на панели задач.'],
        ['Настроить оформление', 'Откройте приложение «Оформление» на рабочем столе или в меню Lagoon OS. Здесь можно менять фон, цвет акцента, стиль окон и значков, а также включать анимацию. Сохраните параметры в наборе, чтобы вернуться к ним позже. Случайный выбор при входе меняет только фон.'],
        ['Выбрать картинку для фона', 'Возьмите изображение из Галереи или импортируйте файл PNG или JPEG размером до 256 КиБ. Каждая сторона картинки должна быть не больше 1024 пикселей. Сохраните набор, чтобы оставить выбранный фон.'],
        ['Подключить камеру', 'Возьмите заряженную цифровую камеру в активную руку и примените её к компьютеру. Откроется Галерея со списком файлов камеры. Для самой съёмки используйте камеру в руке или на штативе.'],
        ['Память и питание', 'Стационарный ПК работает от сети. Для фотографий и видео доступно 256 Qb. Состояние питания, памяти и медиаканала видно в приложении «Устройство».'],
      ]],
      en: ['Desktop computer', 'The Lagoon OS desktop, power, and connecting a camera.', 'computer pc console desktop workspace launcher 256 appearance theme wallpaper background accent icon animation preset files lagoon drive folders documents widget news rates clock sounds', [
        ['Get a desktop computer', 'Order a computer for 50,000 credits from the Service section of the cargo catalog. Unpack the delivered kit with a multitool and provide power.'],
        ['Open Lagoon OS', 'Approach a powered computer and interact with it. Open apps from the desktop or the Lagoon OS menu in the bottom left.'],
        ['Manage windows', 'Drag a window by its title bar. The controls in the upper right minimize, maximize, or close the window. Select a minimized window on the taskbar to restore it.'],
        ['Open files offline', 'In Files, select On this device. Choose a file name to preview it, or use the controls beside it to rename or delete it. Use a camera on the computer and select Connected camera to copy a photo or video. The original stays on the camera.'],
        ['Open personal files', 'When connected, open Files. Lagoon Drive opens the character record owner’s folders on any computer. Transfer photos, videos, notes, and wallpapers or create documents and templates. The cloud note limit appears above the file list. Existing notes stay readable and editable if the limit is reduced. If storage is full, existing files can still be opened, copied to a device, or deleted.'],
        ['Share a file or folder', 'Use a file’s menu to create or revoke a link. For folders, select Organization access and grant read access or permission to add files. Available folders appear under Shared folders.'],
        ['Open the exhibition', 'In Files, open Exhibition. If publishing is available, choose a public Twinker photo post from My posts. Each exhibition card opens its original post.'],
        ['Install a frame or television in an apartment', 'Order a kit from the apartment catalog and use it on a wall in your own apartment. Pick a Lagoon Drive photo for the frame. Open DeepTube on the television or add links to published videos to a music collection. Guests can watch and the owner manages the collections.'],
        ['Configure widgets and sounds', 'Open Widgets and add the clock, DeepTrade rates, news, a photo frame, public Twinker posts, calendar, notes, or Gallery. You can add multiple widgets of the same kind. Choose a picture in Lagoon Drive for the frame. Preview and select startup and shutdown sounds here. Open network settings using the network icon on the taskbar.'],
        ['Customize the desktop', 'Open Appearance from the desktop or Lagoon OS menu. Choose a background, accent color, and styles for windows and icons. Animations can also be enabled. Save your choices as a preset to return to them later. Randomization on sign-in changes only the background.'],
        ['Choose a background image', 'Pick an image from Gallery or import a PNG or JPEG file up to 256 KiB. Each side can be up to 1024 pixels. Save the preset to keep your chosen background.'],
        ['Connect a camera', 'Hold a charged digital camera in your active hand and use it on the computer. Gallery opens with the camera’s files. To take photos or record video, use the camera in your hand or on a tripod.'],
        ['Storage and power', 'The desktop computer runs on station power. It has 256 Qb of photo and video storage. Check power, storage, and the media connection in the Device app.'],
      ]],
    },
    laptop: {
      icon: 'laptop', group: 'devices', related: ['pc', 'system', 'gallery'],
      ru: ['Ноутбук Aurora', 'Открытие крышки, заряд батареи и работа с файлами.', 'ноут лэптоп портативный компьютер аурора аккумулятор батарейка 128', [
        ['Получить ноутбук', 'Aurora доступна в личном снаряжении при наличии соответствующего допуска. Её также можно купить в «УпакМате Премиум» за 25 000 кредитов.'],
        ['Открыть крышку', 'Первое использование открывает крышку и рабочий стол. Держите ноутбук в руке или положите рядом на пол или стол. Если экран не включается, проверьте сменную батарею среднего размера. Полного заряда хватает примерно на 30 минут.'],
        ['Сберечь заряд', 'Ноутбук расходует заряд всё время, пока крышка открыта. Выберите «Закрыть крышку» перед тем, как убрать его в сумку. При закрытии крышки или разряде батареи сеанс закончится.'],
        ['Оставить ноутбук на хранение', 'Закройте крышку и сдайте ноутбук в депозитной ячейке. Файлы, заметки и закладки сохранятся до выдачи. После получения войдите на сайты заново. Для дальнейшего хранения снова сдайте ноутбук.'],
        ['Подключить камеру', 'Примените заряженную камеру из активной руки к открытому ноутбуку с питанием. Для фотографий и видео на ноутбуке доступно 128 Qb. Проверить остаток можно в приложении «Устройство».'],
      ]],
      en: ['Aurora laptop', 'Opening the lid, checking battery charge, and working with files.', 'notebook portable computer battery cell laptop 128', [
        ['Get a laptop', 'Aurora is available in personal equipment with the appropriate access. It can also be bought from FlatpackVend Premium for 25,000 credits.'],
        ['Open the lid', 'Using the laptop opens the lid and the desktop. Hold it in your hand or place it nearby on a table or the floor. If the screen stays off, check the replaceable medium power cell. A full charge lasts about 30 minutes.'],
        ['Save battery power', 'The laptop uses battery charge whenever its lid is open. Choose “Close lid” before placing it in a bag. Closing the lid or running out of power ends the session.'],
        ['Store your laptop', 'Close the lid and deposit the laptop in a safety deposit box. Files, notes and bookmarks are kept until withdrawal. Sign in to sites again after retrieval. Deposit the laptop again to keep storing it.'],
        ['Connect a camera', 'Use a charged camera from your active hand on an open, powered laptop. There is 128 Qb of photo and video storage. Check the remaining space in the Device app.'],
      ]],
    },
    camera: {
      icon: 'camera', group: 'devices', related: ['tripod', 'gallery', 'broadcast'],
      ru: ['Камеры', 'Фотокамера, видеокамера и студийная камера.', 'фотоаппарат фотография фотик видеокамера снять видео снимать записать ролик аурора zoom 64 shutter', [
        ['Купить камеру и штатив', 'В «УпакМате Премиум» фотокамера стоит 5 000 кредитов, штатив — 1 000 кредитов, видеокамера — 10 LC, студийная камера — 100 LC. Для покупки действуют правила доступа к автомату.'],
        ['Выбрать камеру', 'Фотокамера делает снимки. Видеокамера также записывает ролики. Студийная камера поддерживает снимки, видео и прямые эфиры через штатив. Для всех моделей нужна сменная малая батарейка.'],
        ['Сделать снимок', 'Вставьте заряженную батарейку малого размера и откройте камеру в активной руке. Нажмите «Снимок», наведите видоискатель и подтвердите кадр левой кнопкой мыши. Колесо мыши или регулятор меняют зум. Esc возвращает в галерею.'],
        ['Записать видео', 'На видеокамере или студийной камере выберите «Запись», затем начните съёмку левой кнопкой мыши. Этой же кнопкой можно завершить запись досрочно. Длительность видео ограничена одной минутой.'],
        ['Записать музыку', 'Держите камеру не дальше пяти метров от музыкального автомата или переносного проигрывателя. Стены перекрывают звук. Если играют несколько источников, в записи будет слышен самый громкий у камеры. При зуме и съёмке со штатива расстояние считается от камеры.'],
        ['Оставить камеру на хранение', 'Сдайте камеру в депозитной ячейке, чтобы сохранить галерею до выдачи. После получения заново привяжите камеру для эфира.'],
        ['Проверить файлы на камере', 'Снимки и видео сохраняются в галерее камеры. Её память рассчитана на 64 Qb. Для копирования файлов примените камеру к включённому ПК или открытому ноутбуку.'],
      ]],
      en: ['Cameras', 'Photo, video and studio cameras.', 'photo photograph record video recorder handheld camcorder lens shutter zoom 64', [
        ['Buy a camera and tripod', 'At FlatpackVend Premium, a photo camera costs 5,000 credits, a tripod 1,000 credits, a video camera 10 LC, and a studio camera 100 LC. The vendor’s access rules apply.'],
        ['Choose a camera', 'The photo camera takes stills. The video camera also records clips. The studio camera takes photos, records video, and can broadcast live from a tripod. All models take a replaceable small power cell.'],
        ['Take a photo', 'Insert a charged small power cell and open the camera in your active hand. Select “Photo”, aim the viewfinder, and confirm the shot with the left mouse button. Use the mouse wheel or dial to zoom. Esc takes you back to Gallery.'],
        ['Record video', 'On a video or studio camera, select “Record” and use the left mouse button to start recording. Click again to stop early. A video can be up to one minute long.'],
        ['Record music', 'Keep the camera within five meters of a jukebox or portable player. Walls block the sound. If several are playing, the camera records the loudest one at its location. Distance is measured from the camera even when zooming or using a tripod.'],
        ['Store your camera', 'Deposit the camera in a safety deposit box to keep its gallery until withdrawal. Pair it again for broadcasting after retrieval.'],
        ['Check files on the camera', 'Photos and videos are saved to the camera’s gallery. The camera has 64 Qb of storage. To copy files, use it on a powered desktop computer or an open laptop.'],
      ]],
    },
    tripod: {
      icon: 'tripod', group: 'devices', related: ['camera', 'broadcast', 'gallery'],
      ru: ['Штатив', 'Установка камеры и съёмка с задержкой до 60 секунд.', 'тренога стойка таймер отсчет съёмка задержка закрепить снять', [
        ['Подготовить штатив', 'Поставьте штатив на пол и выберите «Разложить штатив» в контекстном меню. Возьмите цифровую камеру в активную руку и примените её к разложенному штативу.'],
        ['Настроить таймер', 'Взаимодействуйте со штативом с установленной камерой. Выберите доступный на вашей камере режим и задайте целое число секунд от 0 до 60. Подтвердите кадр левой кнопкой мыши, чтобы запустить таймер.'],
        ['Снять камеру', 'Завершите съёмку и нажмите «Снять камеру» в окне штатива. Пустой штатив можно сложить через контекстное меню.'],
      ]],
      en: ['Tripod', 'Mounting a camera and shooting with a delay of up to 60 seconds.', 'mount stand timer countdown delay deploy eject shoot pose', [
        ['Set up the tripod', 'Place the tripod on the floor and choose “Deploy tripod” from the context menu. Hold the digital camera in your active hand and use it on the deployed tripod.'],
        ['Set a timer', 'Interact with the tripod while the camera is mounted. Choose a mode supported by the mounted camera and enter a whole number from 0 to 60 seconds. Confirm the shot with the left mouse button to start the timer.'],
        ['Remove the camera', 'Stop shooting and select “Remove camera” in the tripod window. Fold the empty tripod from its context menu.'],
      ]],
    },
    gallery: {
      icon: 'gallery', group: 'apps', related: ['camera', 'broadcast', 'system'],
      ru: ['Галерея и фоторедактор', 'Просмотр записей, импорт с камеры и редактирование фотографий.', 'редактор редакция монтаж кисть ластик jpeg jpg альбом хранилище слои прозрачность копия импорт холст холста оцифровка оцифровать сканер живопись картина рисунок художник', [
        ['Просмотреть или импортировать файл', 'В Галерее выберите фотографию или видео в списке. Чтобы перенести файл с камеры, приложите её к компьютеру и откройте вкладку «Камера». Выберите запись и нажмите «Скопировать на ПК». Исходный файл останется на камере.'],
        ['Оцифровать картину', 'Сохраните рисунок и возьмите обычный или долговечный холст в активную руку. Примените его к работающему ПК или открытому ноутбуку. Держите холст до окончания сканирования. В Галерее появится квадратная копия 768×768 с названием и именем художника. Оригинал останется в руке.'],
        ['Опубликовать работу', 'На сайте выберите фото из Галереи компьютера. Картину можно прикрепить к публикации, выбрать для аватара или обложки. Подпись показывается рядом с работой. Чтобы сделать квадратный коллаж, откройте картину первой и добавьте другие снимки слоями. Один файл может содержать до 16 подписей.'],
        ['Подготовить кадр к публикации', 'В редакторе откройте «Обрезать», укажите отступы слева и сверху, ширину и высоту. Размер полотна можно изменить отдельно. Выберите поворот влево или вправо, добавьте текст и посмотрите, как изменятся цвета до применения настроек. Сохранение создаёт отдельный снимок.'],
        ['Редактировать фотографию', 'Выберите фотографию из локальной Галереи на компьютере и нажмите «Редактировать». Рисуйте кистью, стирайте ластиком, выделяйте и перемещайте фрагменты. Можно добавить пустой слой или другую фотографию, менять порядок, видимость и непрозрачность слоёв.'],
        ['Изменить полотно или цвет', 'Выделите часть изображения и нажмите «Обрезать». Поверните полотно, измените его масштаб, добавьте текст или водяной знак. В «Цветокоррекции» меняются яркость, контраст и насыщенность выбранного слоя.'],
        ['Заказать отпечаток', 'В «Мастерской» закажите фотографию или плакат. Затем выберите снимок в Галерее или в личных файлах Lagoon Drive и нажмите «Печать». Готовый отпечаток можно вставить в обычную или квартирную рамку.'],
        ['Продолжить правку позже', 'Если доступно «Сохранить проект», редактор запишет слои в Lagoon Drive. Откройте проект через приложение «Файлы». Снимки и проекты сохраняют подписи к использованным картинам. При отзыве работы её копии в Lagoon Drive перестают открываться.'],
        ['Сохранить копию', 'Нажмите «Сохранить JPEG». Результат появится в Галерее отдельным файлом. Чтобы освободить память, выберите ненужный файл и подтвердите удаление. Копии на других устройствах сохранятся.'],
      ]],
      en: ['Gallery and photo editor', 'View recordings, import camera files, and edit photos.', 'image picture album brush eraser layers opacity storage transfer copy import jpeg jpg scan digitize painting canvas artist', [
        ['View or import a file', 'In Gallery, select a photo or video from the list. To transfer a file, use the camera on the computer and open the Camera tab. Select a recording and choose “Copy to PC”. The original stays on the camera.'],
        ['Scan a painting', 'Save the painting and hold a regular or durable canvas in your active hand. Use it on a powered desktop or open laptop. Keep holding the canvas until the scan finishes. Gallery receives a square 768×768 copy with the title and artist’s name. You keep the original.'],
        ['Publish artwork', 'On a site, choose a photo from the computer’s Gallery. Attach the painting to a post or select it as an avatar or cover. Credits appear alongside the picture. For a square collage, open the painting first, then add other pictures as layers. A file can include up to 16 credits.'],
        ['Prepare a photo for publication', 'Choose Crop in the editor and set the left and top offsets, width and height. Resize the canvas separately. Rotate left or right, add text and preview colour corrections before applying them. Saving creates a separate photo.'],
        ['Edit a photo', 'Select a photo from the computer’s local Gallery and choose “Edit photo”. Draw with the brush, erase marks, or select and move fragments. Add a blank layer or another photo, and change layer order, visibility, or opacity.'],
        ['Adjust the canvas or color', 'Select a rectangle and choose Crop. Rotate or resize the canvas, then add text or a watermark. Color correction adjusts brightness, contrast, and saturation on the selected layer.'],
        ['Order a print', 'Order a photograph or poster in Workshop. Then choose a photo in Gallery or your Lagoon Drive files and select Print. Display it in a regular or apartment frame.'],
        ['Resume editing later', 'If Save project is available, the editor stores the layers in Lagoon Drive. Open the project from Files. Photos and projects retain artwork credits. Copies in Lagoon Drive become unavailable when the artwork is recalled.'],
        ['Save a copy', 'Select “Save JPEG”. The result appears as a separate Gallery file. To free space, select an unwanted file and confirm deletion. Copies on other devices stay available.'],
      ]],
    },
    broadcast: {
      icon: 'broadcast', group: 'apps', related: ['camera', 'tripod', 'gallery'],
      ru: ['Приложение «Камера»', 'Привязка камеры к компьютеру и проверка готовности комплекта к эфиру.', 'эфир трансляция стрим привязка удаленно название вещание связать', [
        ['Привязать камеру', 'Возьмите заряженную студийную камеру в активную руку и примените её к включённому ПК или открытому ноутбуку. Для подготовки эфира установите привязанную камеру на разложенный штатив.'],
        ['Проверить готовность', 'Откройте приложение «Камера» на рабочем столе. В разделе «Подготовка эфира» виден статус комплекта. Проверьте питание, покрытие сети у обоих устройств и наличие сохранённого кадра.'],
        ['Запустить эфир', 'На штативе нажмите «Кадр эфира», выберите ракурс и подтвердите ЛКМ. После снятия камеры кадр нужно задать заново. На компьютере нажмите «Открыть студию DeepTube», войдите в аккаунт и введите название эфира. Когда комплект готов, нажмите «Начать эфир». Зрители найдут трансляцию в разделе «В эфире».'],
      ]],
      en: ['Camera app', 'Link a camera to a computer and check broadcast readiness.', 'broadcast streaming remote live stream title link pairing', [
        ['Link a camera', 'Hold a charged studio camera in your active hand and use it on a powered desktop computer or open laptop. Mount the linked camera on a deployed tripod to prepare for a broadcast.'],
        ['Check readiness', 'Open the Camera app from the desktop. The Broadcast setup section shows the equipment’s status. Check power and network coverage at both devices, then confirm that a shot has been saved.'],
        ['Go live', 'Select “Frame broadcast” on the tripod, aim and left-click to save the shot. Frame it again after removing the camera. On the computer, choose “Open DeepTube Studio”, sign in, and enter a stream title. When the equipment is ready, choose “Go live”. Viewers can find the stream in the Live section.'],
      ]],
    },
    calculator: {
      icon: 'calculator', group: 'apps', related: ['notes', 'pc'],
      ru: ['Калькулятор', 'Арифметика и проценты с кнопок или клавиатуры.', 'расчет считать сумма деление умножение вычитание сложение число математика', [
        ['Посчитать выражение', 'Откройте «Калькулятор», введите первое число, выберите операцию и введите второе число. Нажмите «=» или Enter. Для десятичной дроби с клавиатуры подойдут точка и запятая.'],
        ['Управлять вводом', 'Backspace удаляет последнюю цифру, а Delete или AC сбрасывают вычисление. «±» меняет знак, а «%» переводит введённое число в проценты. При сложении и вычитании проценты берутся от первого числа.'],
      ]],
      en: ['Calculator', 'Arithmetic and percentages using buttons or the keyboard.', 'calculate maths division multiplication addition subtraction numbers count', [
        ['Evaluate an expression', 'Open Calculator, enter the first number, choose an operation, and enter the second number. Press “=” or Enter. On the keyboard, either a period or a comma works as the decimal separator.'],
        ['Control input', 'Backspace removes the last digit, and Delete or AC clears the calculation. “±” changes the sign, and “%” converts the entered number to a percentage. With addition and subtraction, the percentage is based on the first number.'],
      ]],
    },
    notes: {
      icon: 'notes', group: 'apps', related: ['pc', 'laptop', 'system'],
      ru: ['Заметки', 'Общие записи на устройстве с автоматическим сохранением.', 'блокнот текст записка черновик заметка редактировать удалить автосохранение', [
        ['Записать текст', 'Откройте «Заметки» и нажмите «Новая заметка». Введите название и текст. Изменения отправляются на сервер автоматически. Дождитесь статуса «Сохранено», прежде чем закрыть Lagoon OS.'],
        ['Найти или удалить заметку', 'Список заметок этого компьютера находится слева. Заметки доступны другим пользователям этого устройства. Чтобы удалить запись, выберите её, нажмите «Удалить» и подтвердите.'],
      ]],
      en: ['Notes', 'Shared notes on the device with automatic saving.', 'notepad memo text write draft delete autosave', [
        ['Write a note', 'Open Notes and choose “New note”. Enter a title and body. Edits are sent to the server automatically. Wait for the “Saved” status before closing Lagoon OS.'],
        ['Find or delete a note', 'This computer’s notes are listed on the left. Other users of the same device can access them. To remove a note, select it, choose “Delete”, and confirm.'],
      ]],
    },
    system: {
      icon: 'device', group: 'apps', related: ['pc', 'laptop', 'network'],
      ru: ['Приложение «Устройство»', 'Память, питание, сеть, медиаканал и привязка камеры в одном окне.', 'система монитор информация батарея заряд место статус диагностика диск', [
        ['Открыть сведения', 'Выберите «Устройство» на рабочем столе или нажмите на индикатор памяти и питания. Для управления подключением выберите «Сеть».'],
        ['Проверить состояние', 'Окно показывает занятую и общую память, число файлов в Галерее, питание, состояние сети и медиаканала и наличие привязанной камеры. На ноутбуке отображается процент заряда, на ПК — питание от сети.'],
      ]],
      en: ['Device app', 'Storage, power, network, the media channel, and the camera link in one window.', 'status system information disk diagnostic drive battery power storage', [
        ['Open device details', 'Select Device on the desktop or click the storage and power indicator. Select Network to manage your connection.'],
        ['Read the status', 'The window shows used and total storage, the number of Gallery files, power, network and media channel status, and whether a camera is linked. A laptop shows its charge percentage, while a desktop shows AC power.'],
      ]],
    },
    browser: {
      icon: 'globe', group: 'apps', related: ['pc', 'notes', 'network'],
      ru: ['Браузер Lagoon', 'Встроенные сайты, поиск, вкладки и закладки устройства.', 'интернет веб сайт портал адрес строка история поиск помощь search.dl help.dl избранное', [
        ['Открыть страницу или найти инструкцию', 'Введите search.dl, help.dl, twinker.dl, deeptube.dl, news.dl, breddit.dl, dlchat.dl, deeptrade.dl, tetris.dl или sites.dl в строку браузера. Поиск находит сервисы LagoonNet, сайты сообщества, инструкции и опубликованные статьи.'],
        ['Читать и выпускать новости', 'Газета Caelestinus News открывается на news.dl без входа. На главной показаны три главных материала, в архиве можно выбрать даты и рубрику. Кнопка «Обсудить в Twinker» ведёт к обсуждению статьи. Редакторам доступна «Редакция». Перед выходом дождитесь отметки «Черновик сохранён». При выпуске статьи газета автоматически укажет ваше имя.'],
        ['Войти на сайт LagoonNet', 'На Twinker, DeepTube, Breddit и DLChat используются отдельные аккаунты. Логин, пароль и одноразовый код сброса вводятся в защищённом окне Lagoon OS. Вы можете запомнить вход на этом компьютере или ноутбуке, выйти и завершить свои другие сеансы в списке на сайте.'],
        ['Переписываться в DLChat', 'Войдите на dlchat.dl и найдите собеседника по имени или @логину. Через плюс у сообщения выберите до четырёх фотографий. Снимки из галереи и подключённой камеры доступны всем. Если доступен импорт файлов, можно выбрать PNG или JPEG до 256 КиБ и 1024 × 1024.'],
        ['Управлять доступом в DLChat', 'В закрытой группе участники видят историю с момента вступления. В канале видны и старые публикации. При жалобе модераторы получат копию сообщения и до пяти видимых сообщений с каждой стороны. Помните, что следующий пользователь устройства сможет читать ваши чаты, если вы сохранили вход.'],
        ['Обсуждать темы в Breddit', 'На breddit.dl выберите доску, откройте тред или начните свой. Гости тоже могут писать и жаловаться. По умолчанию виден псевдоним в пределах треда. После входа можно подписаться своим @логином. Администрация видит автора в обоих случаях. Кнопка «Ответить» вставляет номер сообщения. Выберите «Не поднимать тему», чтобы оставить тред на месте. Можно приложить до четырёх фото из галереи или подключённой камеры. Архив доступен для чтения 90 дней.'],
        ['Работать со вкладками', 'Кнопка «+» открывает вкладку. Одновременно доступно до восьми вкладок. Стрелки переключают посещённые страницы текущей вкладки, круговая стрелка обновляет страницу, а кнопка с домиком возвращает на поиск. Вкладки и история хранятся до конца сеанса.'],
        ['Добавить закладку', 'Откройте встроенную страницу и нажмите звёздочку в адресной строке. Закладки видны всем пользователям этого компьютера или ноутбука. Список закладок открывается отдельной кнопкой рядом с адресной строкой.'],
        ['Узнать охват', 'Если у публикации Twinker доступна «Статистика», откройте её. «Охват» показывает число читателей, которые видели карточку хотя бы секунду или открыли публикацию. «Открытия» учитывают только тех, кто открыл запись. В DeepTube Studio кнопка «Динамика канала» показывает первые просмотры каждого ролика за выбранный период.'],
        ['Подключиться к сети', 'Откройте «Сеть» через значок сигнала на нижней панели и нажмите «Проверить подключение». Когда доступ восстановится, браузер снова покажет открытые страницы и результаты поиска. Справку Lagoon OS можно читать без сети.'],
        ['Установить радиомаяк', 'В карго в разделе «Шаттл» радиомаяк стоит 150 000 кредитов. Распакуйте его и закрепите над высоковольтным кабелем. Маяку требуется 30 кВт. Его сигнал доступен всем устройствам на той же карте в радиусе 1 км, в том числе за стенами.'],
      ]],
      en: ['Lagoon Browser', 'Built-in sites, search, tabs, and bookmarks on the device.', 'web internet website portal address bar history favorite favourites search.dl help.dl support', [
        ['Open a page or find instructions', 'Enter search.dl, help.dl, twinker.dl, deeptube.dl, news.dl, breddit.dl, dlchat.dl, deeptrade.dl, tetris.dl, or sites.dl in the browser bar. Search finds LagoonNet services, community sites, guides, and published news articles.'],
        ['Read and publish news', 'Open news.dl to read Caelestinus News without signing in. The front page features three stories. Filter the archive by section or date, or use Discuss on Twinker to join a conversation. Editors can write articles in the Newsroom. Wait for Draft saved before leaving. Your name is added to the byline when the article is first published.'],
        ['Sign in to LagoonNet', 'Twinker, DeepTube, Breddit, and DLChat each use a separate account. Enter your login, password, and one-time reset code in the secure Lagoon OS window. You can remember the sign-in on this desktop or laptop, sign out, or end your other sessions from the site’s session list.'],
        ['Send messages in DLChat', 'Sign in at dlchat.dl and find people by name or @login. Press + beside the message to attach up to four photos from the gallery or paired camera. If file import is available, you can also choose PNG or JPEG files up to 256 KiB and 1024 × 1024.'],
        ['Control access in DLChat', 'Private groups show messages since joining. Channels include earlier posts. Reports send moderators a snapshot with up to five visible messages on each side. Anyone using this device can read your chats if you remember your login.'],
        ['Discuss topics on Breddit', 'Choose a board on breddit.dl and open a thread or start your own. Guests can post and report. By default, your anonymous ID is specific to the thread. Sign in to post under your @login instead. Moderators can identify the author in both cases. Click Reply to quote a post. Select “Do not bump this thread” to leave the thread in place. Attach up to four photos from the gallery or paired camera. Archived threads stay readable for 90 days.'],
        ['Use tabs', 'Click “+” to open a tab. Up to eight tabs can be open at a time. The arrows move through the current tab’s visited pages, the circular arrow reloads, and the home button returns to search. Tabs and history last until the end of the session.'],
        ['Save a bookmark', 'Open a built-in page and click the star in the address bar. Bookmarks are shared by users of this desktop computer or laptop. Open the bookmarks list from the button beside the address bar.'],
        ['Check reach', 'If Analytics is available on your Twinker post, open it. Reach counts readers who saw the card for at least one second or opened the post. Opens counts only readers who opened the post. In DeepTube Studio select Channel trends to see first views per video during the selected period.'],
        ['Connect to the network', 'Open Network using the signal icon on the taskbar and select Check connection. Open pages and search results return once the connection is restored. You can read Lagoon OS Help offline.'],
        ['Install a radio beacon', 'Order a radio beacon from the Shuttle section of the cargo catalog for 150,000 credits. Unpack it and anchor it over a high-voltage cable. The beacon draws 30 kW. Its signal reaches all devices on the same map within 1 km, including through walls.'],
      ]],
    },
    network: {
      icon: 'globe', group: 'apps', related: ['browser', 'system', 'equipment'],
      ru: ['Сеть LagoonNet', 'Подключение, проверка связи и работа без сети.', 'покрытие связь интернет значок панель задач загрузка диагностика офлайн маяк подключить отключить', [
        ['Открыть настройки сети', 'Нажмите на значок сигнала в панели задач или откройте «Сеть» через меню Lagoon OS. Здесь можно включить или отключить своё подключение на этом устройстве. Ваш выбор действует до конца смены и сохраняется при повторном открытии компьютера.'],
        ['Проверить подключение', 'Нажмите «Проверить подключение». Устройство покажет, подключено ли оно к LagoonNet, доступно ли покрытие или отключено ли подключение в настройках. Если связи нет, проверьте питание своего маяка или вернитесь в зону покрытия.'],
        ['Работать без сети', 'Сайты, облачные файлы и уведомления ждут подключения. Локальная Галерея, Заметки, Калькулятор и эта справка доступны на работающем устройстве. Чтобы вернуть доступ, включите LagoonNet через значок сети.'],
      ]],
      en: ['LagoonNet Network', 'Manage your connection, check coverage, and work offline.', 'coverage connection internet icon taskbar loading diagnostics offline beacon connect disconnect', [
        ['Open network settings', 'Select the signal icon on the taskbar or open Network from the Lagoon OS menu. You can enable or disable your connection on this device. Your choice lasts for the shift and applies when you reopen the same computer.'],
        ['Check connection', 'Select Check connection. The device reports whether LagoonNet is connected, coverage is unavailable, or you have disabled the connection. If coverage is unavailable, check your beacon’s power or return to an area with coverage.'],
        ['Work offline', 'Websites, cloud files, and notifications wait for a connection. Local Gallery, Notes, Calculator, and this Help remain available on a working device. To reconnect, enable LagoonNet using the network icon.'],
      ]],
    },
    equipment: {
      icon: 'monitor', group: 'devices', related: ['pc', 'laptop', 'camera', 'network'],
      ru: ['Покупка оборудования', 'Где заказать компьютер, камеры и оборудование LagoonNet.', 'купить карго заказ оборудование цена упакмат премиум планшет LC кредиты фоторамка телевизор', [
        ['Карго', 'Стационарный компьютер Lagoon OS стоит 50 000 кредитов в разделе «Сервис». Радиомаяк LagoonNet стоит 150 000 кредитов в разделе «Шаттл». Распакуйте комплекты мультитулом. Маяк следует закрепить над высоковольтным кабелем с запасом мощности 30 кВт. Его сигнал достигает устройств на той же карте в радиусе 1 км.'],
        ['УпакМат Премиум', 'Ноутбук Aurora стоит 25 000 кредитов, фотокамера — 5 000, штатив — 1 000. За видеокамеру автомат принимает 10 LC, за студийную камеру — 100 LC. Подготовьте среднюю батарею для ноутбука и малую для камеры.'],
        ['Квартирный каталог', 'Цифровая фоторамка находится в разделе «Картины», настенный телевизор — в «Декоре». Закажите комплект и примените его к стене своей квартиры. После установки выберите снимок из Lagoon Drive или откройте DeepTube на телевизоре.'],
      ]],
      en: ['Buying equipment', 'Where to order computers, cameras, and LagoonNet equipment.', 'buy cargo order equipment price flatpackvend premium laptop LC credits photo frame television', [
        ['Cargo catalog', 'A Lagoon OS desktop costs 50,000 credits in Service. A LagoonNet radio beacon costs 150,000 credits in Shuttle. Unpack each kit with a multitool. Anchor the beacon over a high-voltage cable with 30 kW of spare capacity. Its signal reaches devices on the same map within 1 km.'],
        ['FlatpackVend Premium', 'An Aurora laptop costs 25,000 credits, a photo camera 5,000, and a tripod 1,000. The vendor charges 10 LC for a video camera and 100 LC for a studio camera. Prepare a medium power cell for the laptop and a small one for the camera.'],
        ['Apartment catalog', 'Find the digital photo frame under Paintings and the wall television under Decor. Order a kit and use it on a wall in your own apartment. Then choose a photo from Lagoon Drive or open DeepTube on the television.'],
      ]],
    },
    workshop: {
      icon: 'feather', group: 'apps', related: ['pc', 'browser', 'equipment'],
      ru: ['Мастерская Lagoon OS', 'Оформление, сайты, студия и настройки имущества.', 'организация клуб страница сайт имущество квартира шаттл оформление эмблема неон экипаж галерея подписка каталог', [
        ['Открыть Мастерскую', 'Выберите «Мастерская» на рабочем столе или в меню Lagoon OS. В коллекциях и каталоге можно посмотреть доступные вещи и оформление. Доступ к инструментам зависит от вашего уровня.'],
        ['Управлять имуществом', 'В разделе «Имущество» хозяин квартиры может менять стены и свет, установить неоновую вывеску или включить гостевую книгу. Владелец шаттла может выбрать отделку, оформить табличку и эмблему организации, открыть страницу судна и управлять экипажем. Экипаж видит свою галерею на борту.'],
        ['Выпустить страницу или эфир', 'В Pages можно собрать страницу и опубликовать её в каталоге сайтов. В разделе «Организации» доступны клубы и их оформление. DeepTube Studio собирает сцены, очереди роликов и эфиры с подключённой студийной камерой.'],
      ]],
      en: ['Lagoon OS Workshop', 'Customize your workspace, publish pages, run a studio, and manage property.', 'organization club page site property apartment shuttle appearance crest neon crew gallery subscription store', [
        ['Open Workshop', 'Select Workshop on the desktop or in the Lagoon OS menu. Browse Collections and Store for available equipment and styles. Your tier determines which tools you can use.'],
        ['Manage property', 'Under Property, an apartment owner can change the walls and lighting, place a neon sign, or open a guestbook. A shuttle owner can choose a finish, install a nameplate or organization crest, publish a vessel page, and manage the crew. Crew members can view their gallery aboard the shuttle.'],
        ['Publish a page or run a broadcast', 'Use Pages to build a page and publish it in the site directory. Organizations lists clubs and their branding options. In DeepTube Studio you can arrange scenes and video queues or broadcast with a linked studio camera.'],
      ]],
    },
  };

  window.lagoonHelp = { articles };
})();
