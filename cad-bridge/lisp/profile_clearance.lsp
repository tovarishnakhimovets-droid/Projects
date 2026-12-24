;; PROFILEGAP. Один раз укажите слой или наружные грани рабочей трубы
;; и футляров. Рамкой охватите графическую часть одного профиля.
;; Пересечки – окружности и полные эллипсы, рабочие грани – отрезки
;; и прямолинейные LW-полилинии. Горизонталь профиля совпадает с X ПСК.
;; Оформление – размерный стиль «Расстояния на профиле» в текущем DWG.
;; Если стиля нет, перенесите его вместе с размером-образцом.
;; Коэффициент переводит единицу Y в метры. По умолчанию берется из стиля.
;; Для другого масштаба введите коэффициент или выберите калибровку по рискам.
;; Результат – штатные вертикальные размеры, одной операцией отмены.
;; Спорные места выводятся в командную строку с X и handle пересечки.
;; Загрузка файла ничего в DWG не меняет. Команда не сохраняет DWG.

(defun profile-gap:selection-data (selection / index result)
  (setq index 0)
  (if selection
    (repeat (sslength selection)
      (setq result (cons (entget (ssname selection (float index))) result)
            index (1+ index))))
  (reverse result))

(defun profile-gap:edge (a b)
  ;; The endpoints are stored left to right in profile coordinates.
  (cond
    ((equal (car a) (car b) 1e-6) nil)
    ((< (car a) (car b)) (list (car a) (cadr a) (car b) (cadr b)))
    (t (list (car b) (cadr b) (car a) (cadr a)))))

(defun profile-gap:edges (data / curve index count first next edge result straight)
  (if (= (cdr (assoc 0 data)) "LINE")
    (if (setq edge (profile-gap:edge (trans (cdr (assoc 10 data)) 0 1)
                                   (trans (cdr (assoc 11 data)) 0 1)))
      (list edge))
    (progn
      (setq curve (vlax-ename->vla-object (cdr (assoc -1 data)))
            count (fix (vlax-curve-getEndParam curve))
            first (trans (vlax-curve-getStartPoint curve) 0 1)
            index 0
            straight t)
      (while (and straight (< index count))
        (setq straight (equal (vla-GetBulge curve index) 0.0 1e-12)
              index (1+ index)
              next (trans (vlax-curve-getPointAtParam curve index) 0 1))
        (if (setq edge (profile-gap:edge first next))
          (setq result (cons edge result)))
        (setq first next))
      (if straight result))))

(defun profile-gap:working-edges (objects layer / data edges)
  (foreach data objects
    (if (and (member (cdr (assoc 0 data)) '("LINE" "LWPOLYLINE"))
             (or (null layer) (= layer (cdr (assoc 8 data)))))
      (setq edges (append (profile-gap:edges data) edges))))
  edges)

(defun profile-gap:runs (edges / edge limits run runs)
  ;; Exported pipe walls have common station limits. Treat separate
  ;; overlapping runs as one section only when their Y intervals overlap.
  (foreach edge edges
    (setq limits (list (car edge) (caddr edge))
          run (vl-some '(lambda (item) (if (equal limits (car item) 1e-6) item)) runs))
    (setq runs (if run
                 (subst (cons (car run) (cons edge (cdr run))) run runs)
                 (cons (list limits edge) runs))))
  runs)

(defun profile-gap:band-at (edges station / edge x1 x2 fraction y bottom top)
  (foreach edge edges
    (setq x1 (car edge) x2 (caddr edge))
    (if (<= (- x1 1e-6) station (+ x2 1e-6))
      (progn
        (setq fraction (max 0.0 (min 1.0 (/ (- station x1) (- x2 x1))))
              y (+ (cadr edge) (* fraction (- (cadddr edge) (cadr edge))))
              bottom (if bottom (min bottom y) y)
              top (if top (max top y) y)))))
  (if (and bottom (> (- top bottom) 1e-6))
    (list bottom top)))

(defun profile-gap:section (edges runs station / run band bands section connected)
  (if (null runs)
    (profile-gap:band-at edges station)
    (progn
      (foreach run runs
        (if (and (setq band (profile-gap:band-at (cdr run) station))
                 ;; Tall, narrow spans in layer mode are manholes.
                 (<= (- (cadr band) (car band)) (- (cadar run) (caar run))))
          (setq bands (cons band bands))))
      (setq bands (vl-sort bands
                    '(lambda (a b)
                       (if (= (car a) (car b))
                         (< (cadr a) (cadr b))
                         (< (car a) (car b)))))
            section (car bands)
            connected t)
      (foreach band (cdr bands)
        (if (<= (car band) (+ (cadr section) 1e-6))
          (setq section (list (car section) (max (cadr band) (cadr section))))
          (setq connected nil)))
      (if connected section))))

(defun profile-gap:crossing (data / kind entity normal center major ratio span radius-x radius-y)
  ;; Record: station, center Y, half width, radius at the station, handle.
  (setq kind (cdr (assoc 0 data))
        entity (cdr (assoc -1 data))
        normal (cond ((cdr (assoc 210 data))) ('(0.0 0.0 1.0))))
  (if (and (equal (car normal) 0.0 1e-6) (equal (cadr normal) 0.0 1e-6))
    (cond
      ((= kind "CIRCLE")
       (setq center (trans (cdr (assoc 10 data)) entity 1)
             radius-x (cdr (assoc 40 data)) radius-y radius-x))
      ((and (= kind "ELLIPSE")
            (equal (- (cdr (assoc 42 data)) (cdr (assoc 41 data))) (* 2.0 pi) 1e-6))
       (setq center (trans (cdr (assoc 10 data)) 0 1)
             major (trans (cdr (assoc 11 data)) 0 1 t)
             ratio (cdr (assoc 40 data))
             span (+ (expt (car major) 2) (expt (cadr major) 2))
             radius-x (sqrt (+ (expt (car major) 2) (expt (* ratio (cadr major)) 2))))
       ;; Vertical chord through the center, including tilted ellipses.
       (if (> radius-x 0.0)
         (setq radius-y (/ (* ratio span) radius-x))))))
  (if (and radius-y (> radius-y 0.0))
    (list (car center) (cadr center) radius-x radius-y (cdr (assoc 5 data)))))

(defun profile-gap:crossings (objects corner-a corner-b / data item center existing crossings)
  (foreach data objects
    (if (and (member (cdr (assoc 0 data)) '("CIRCLE" "ELLIPSE"))
             (setq item (profile-gap:crossing data))
             (<= (min (car corner-a) (car corner-b)) (car item) (max (car corner-a) (car corner-b)))
             (<= (min (cadr corner-a) (cadr corner-b)) (cadr item) (max (cadr corner-a) (cadr corner-b))))
      (progn
        (setq center (list (car item) (cadr item))
              existing (vl-some
                         '(lambda (other)
                            (if (equal center (list (car other) (cadr other)) 1e-6) other))
                         crossings))
        (setq crossings
          (if existing
            (subst (list (car existing) (cadr existing)
                         (max (caddr existing) (caddr item))
                         (max (cadddr existing) (cadddr item))
                         (if (> (cadddr item) (cadddr existing)) (nth 4 item) (nth 4 existing)))
                   existing crossings)
            (cons item crossings))))))
  (vl-sort crossings
    '(lambda (a b)
       (if (= (car a) (car b)) (< (cadr a) (cadr b)) (< (car a) (car b))))))

(defun profile-gap:overlapping-crossing-p (crossing crossings)
  (vl-some
    '(lambda (other)
       (and (/= (nth 4 crossing) (nth 4 other))
            (< (abs (- (car crossing) (car other))) (+ (caddr crossing) (caddr other)))
            (< (abs (- (cadr crossing) (cadr other))) (+ (cadddr crossing) (cadddr other)))))
    crossings))

(defun profile-gap:dimension-points (data / p q)
  (if (and (= (cdr (assoc 0 data)) "DIMENSION")
           (member (logand 7 (cdr (assoc 70 data))) '(0 1))
           (setq p (cdr (assoc 13 data)))
           (setq q (cdr (assoc 14 data))))
    (list (trans p 0 1) (trans q 0 1))))

(defun profile-gap:point-pair (station bottom top)
  (list (list station bottom) (list station top)))

(defun profile-gap:dimension-exists-p (points existing)
  (vl-some
    '(lambda (pair)
       (or (equal points pair 1e-6) (equal points (reverse pair) 1e-6)))
    existing))

(defun profile-gap:plan (crossing pipe crossings existing / station lower upper points)
  (setq station (car crossing)
        lower (- (cadr crossing) (cadddr crossing))
        upper (+ (cadr crossing) (cadddr crossing)))
  (cond
    ((null pipe) "не определены наружные грани трубы")
    ((profile-gap:overlapping-crossing-p crossing crossings) "накладываются контуры пересечек")
    ((setq points
       (cond
         ((> lower (+ (cadr pipe) 1e-6))
          (profile-gap:point-pair station (cadr pipe) lower))
         ((< upper (- (car pipe) 1e-6))
          (profile-gap:point-pair station upper (car pipe)))))
     (if (profile-gap:dimension-exists-p points existing) 'existing points))
    (t "нет просвета по вертикали")))

(defun profile-gap:source (/ pick data)
  (initget "Объекты Objects")
  (setq pick (entsel "\nГрань рабочей трубы для выбора по слою или [Объекты/Objects]: "))
  (cond
    ((member pick '("Объекты" "Objects"))
     (princ "\nВыберите наружные грани рабочей трубы и футляров: ")
     (profile-gap:selection-data (ssget '((0 . "LINE,LWPOLYLINE")))))
    ((and pick (setq data (entget (car pick)))
          (member (cdr (assoc 0 data)) '("LINE" "LWPOLYLINE")))
     (cdr (assoc 8 data)))))

(defun profile-gap:measure (objects source corner-a corner-b
                           / layer edges runs crossings existing data points entry plan plans skipped)
  (if (eq (type source) 'STR) (setq layer source))
  (setq edges (profile-gap:working-edges (if layer objects source) layer)
        runs (if layer (profile-gap:runs edges))
        crossings (profile-gap:crossings objects corner-a corner-b)
        skipped 0)
  (foreach data objects
    (if (setq points (profile-gap:dimension-points data))
      (setq existing (cons (mapcar '(lambda (p) (list (car p) (cadr p))) points) existing))))
  (foreach entry crossings
    (setq plan (profile-gap:plan entry
                 (profile-gap:section edges runs (car entry)) crossings existing))
    (cond
      ((eq (type plan) 'STR)
       (setq skipped (1+ skipped))
       (princ (strcat "\nX " (rtos (car entry) 2 3) ", handle " (nth 4 entry) " – " plan ".")))
      ((listp plan) (setq plans (cons (list plan entry) plans)))))
  (list crossings (reverse plans) skipped))

(defun profile-gap:style-value (data code fallback)
  (cond ((cdr (assoc code data))) (fallback)))

(defun profile-gap:factor (default / value a b rise)
  (initget 6 "Калибровка Calibrate")
  (setq value (getreal
                (strcat "\nМетров на единицу по вертикали [Калибровка/Calibrate] <"
                        (rtos default 2 8) ">: ")))
  (cond
    ((numberp value) value)
    ((null value) default)
    ((and (setq a (getpoint "\nПервая высотная риска профиля: "))
          (setq b (getpoint a "\nВторая высотная риска: "))
          (not (equal (cadr a) (cadr b) 1e-6)))
     (initget 7)
     (setq rise (getreal "\nРазность отметок в метрах: "))
     (/ rise (abs (- (cadr a) (cadr b)))))))

(defun profile-gap:locked-layer-p (layer)
  (/= 0 (logand 4 (cdr (assoc 70 (tblsearch "LAYER" layer))))))

(defun profile-gap:label-style (style / text-record text-data scale height padding)
  ;; Read DIMSTYLE without restoring it as the current dimension style.
  (setq text-record (cdr (assoc 340 style))
        text-data (if text-record (entget text-record) (tblsearch "STYLE" "Standard"))
        scale (profile-gap:style-value style 40 1.0)
        scale (if (> scale 0.0) scale 1.0)
        height (* scale (max 1e-6 (profile-gap:style-value style 140 2.5)
                                  (profile-gap:style-value text-data 40 0.0)))
        padding (max (/ height 3.0) (* scale (abs (profile-gap:style-value style 147 0.625)))))
  (list (cons 'font (cdr (assoc 2 text-data)))
        (cons 'height height)
        (cons 'padding padding)
        (cons 'precision (profile-gap:style-value style 271 2))
        (cons 'separator (chr (profile-gap:style-value style 278 46)))
        (cons 'format (profile-gap:style-value style 3 ""))))

(defun profile-gap:label-length (value style height / number-text text-format text-value bounds)
  (setq number-text (vl-string-subst (cdr (assoc 'separator style)) "."
                      (rtos value 2 (cdr (assoc 'precision style))))
        text-format (cdr (assoc 'format style))
        text-value (if (vl-string-search "<>" text-format)
                     (vl-string-subst number-text "<>" text-format)
                     (strcat number-text text-format))
        bounds (textbox (list '(0 . "TEXT") (cons 1 text-value)
                              (cons 7 (cdr (assoc 'font style))) (cons 40 height))))
  (if bounds
    (max height (- (caadr bounds) (caar bounds)))
    (* height (max 1 (strlen text-value)))))

(defun profile-gap:label-position (points crossing crossings labels factor style
                                  / x bottom top height padding length-estimate side edge y)
  (setq x (caar points) bottom (cadar points) top (cadadr points)
        height (cdr (assoc 'height style))
        padding (cdr (assoc 'padding style))
        length-estimate (profile-gap:label-length (* factor (- top bottom)) style height))
  (if (or (< (- top bottom) (+ length-estimate (* 2.0 padding)))
          (vl-some '(lambda (other)
                      (and (/= (nth 4 crossing) (nth 4 other))
                           (< (abs (- x (car other))) (+ (caddr other) height padding))))
                   crossings))
    (progn
      ;; Move outward past the crossing. Stagger labels at nearby stations.
      (setq side (if (> (cadr crossing) top) 1.0 -1.0)
            edge (+ (cadr crossing) (* side (cadddr crossing)))
            y (+ edge (* side (+ padding (/ length-estimate 2.0)))))
      (while (vl-some '(lambda (label)
                        (and (< (abs (- x (car label))) (+ height padding))
                             (< (abs (- y (cadr label))) (+ (/ (+ length-estimate (caddr label)) 2.0) padding))))
                      labels)
        (setq y (+ y (* side (+ length-estimate padding)))))
      (list x y length-estimate))))

(defun profile-gap:point-wcs (point)
  (vlax-3d-point (trans (list (car point) (cadr point) 0.0) 1 0)))

(defun profile-gap:add-dimension (space points rotation)
  (vla-AddDimRotated space
    (profile-gap:point-wcs (car points))
    (profile-gap:point-wcs (cadr points))
    (profile-gap:point-wcs (list (caar points) (/ (+ (cadar points) (cadadr points)) 2.0)))
    rotation))

(defun profile-gap:format-dimension (dimension style-name factor style-factor label)
  (vla-put-StyleName dimension style-name)
  (if (not (equal factor style-factor 1e-12))
    (vla-put-LinearScaleFactor dimension factor))
  (if label (vla-put-TextPosition dimension (profile-gap:point-wcs label)))
  (vla-Update dimension))

(defun c:PROFILEGAP (/ *error* doc space undo-open written source corner-a corner-b objects
                        measurement crossings plans style-name style style-factor factor label-style
                        axis rotation entry points label labels dimension)
  (vl-load-com)
  (setq style-name "Расстояния на профиле")
  (defun *error* (message / item)
    (foreach item written (vl-catch-all-apply 'vla-Delete (list item)))
    (if undo-open (vl-catch-all-apply 'vla-EndUndoMark (list doc)))
    (if (not (wcmatch (strcase message) "*CANCEL*,*QUIT*,*BREAK*"))
      (princ (strcat "\nPROFILEGAP – " message)))
    (princ))

  (cond
    ((not (setq style (tblobjname "DIMSTYLE" style-name)))
     (princ (strcat "\nПеренесите в чертеж размер-образец со стилем «" style-name "».")))
    ((profile-gap:locked-layer-p (getvar "CLAYER"))
     (princ "\nТекущий слой заблокирован. Выберите слой для размеров."))
    ((not (equal (trans '(0.0 0.0 1.0) 1 0 t) '(0.0 0.0 1.0) 1e-6))
     (princ "\nПлоскость XY текущей ПСК должна быть параллельна плоскости профиля."))
    ((null (setq source (profile-gap:source)))
     (princ "\nРабочий контур не выбран."))
    ((not (and (setq corner-a (getpoint "\nПервый угол рамки графической части профиля: "))
               (setq corner-b (getcorner corner-a "\nПротивоположный угол рамки: ")))))
    (t
     (setq objects (profile-gap:selection-data
                     (ssget "_C" corner-a corner-b '((0 . "LINE,LWPOLYLINE,CIRCLE,ELLIPSE,DIMENSION"))))
           measurement (profile-gap:measure objects source corner-a corner-b)
           crossings (car measurement)
           plans (cadr measurement)
           style (entget style)
           style-factor (abs (profile-gap:style-value style 144 1.0)))
     (cond
       ((null crossings)
        (princ "\nВ рамке нет пересечек в виде окружностей или полных эллипсов."))
       ((null plans)
        (princ "\nНовых размеров для выбранного профиля нет."))
       ((null (setq factor (profile-gap:factor style-factor)))
        (princ "\nКоэффициент не задан. Укажите две риски с разными отметками."))
       (t
        (setq label-style (profile-gap:label-style style)
              doc (vla-get-ActiveDocument (vlax-get-acad-object))
              space (if (= (getvar "CVPORT") 1) (vla-get-PaperSpace doc) (vla-get-ModelSpace doc))
              axis (trans '(0.0 1.0 0.0) 1 0 t)
              rotation (atan (cadr axis) (car axis)))
        (if (< rotation 0.0) (setq rotation (+ rotation (* 2.0 pi))))
        (if (zerop (logand 8 (getvar "UNDOCTL")))
          (progn (vla-StartUndoMark doc) (setq undo-open t)))
        (foreach entry plans
          (setq points (car entry)
                label (profile-gap:label-position points (cadr entry) crossings labels factor label-style)
                dimension (profile-gap:add-dimension space points rotation)
                written (cons dimension written))
          (profile-gap:format-dimension dimension style-name factor style-factor label)
          (if label (setq labels (cons label labels))))
        (if undo-open (vla-EndUndoMark doc))
        (princ (strcat "\nРазмеров добавлено " (itoa (length written))
                       ", для проверки " (itoa (caddr measurement))
                       ". Стиль «" style-name "»."))
        (setq undo-open nil written nil)))))
  (princ))

(princ)
