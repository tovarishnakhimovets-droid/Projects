;;; BWEXTRUDEWALLS - build 3D solids from horizontal model-space wall profiles.
;;; Arguments: output layer name and ((wall-handle height ((void-handle height) ...)) ...).
;;; Profiles are existing, closed WCS XY lightweight polylines. Heights use drawing units.
;;; Subtracts each void from its wall, retains every input profile, and returns solid handles.
;;; Call from AutoLISP or the DWG bridge with arguments. Loading this file makes no drawing changes.

(defun bww:profile (handle height model-owner / entity data layer flags)
  (if (and (eq (type handle) 'STR)
           (numberp height) (> height 0.000001) (<= height 1000000.0)
           (setq entity (handent handle))
           (setq data (entget entity))
           (= (cdr (assoc 0 data)) "LWPOLYLINE")
           (equal (cdr (assoc 330 data)) model-owner)
           (assoc 70 data)
           (= 1 (logand 1 (cdr (assoc 70 data))))
           (equal (cond ((cdr (assoc 210 data))) (T '(0.0 0.0 1.0)))
                  '(0.0 0.0 1.0) 0.000001)
           (setq layer (tblsearch "LAYER" (cdr (assoc 8 data))))
           (setq flags (cdr (assoc 70 layer)))
           (= 0 (logand 21 flags)))
    (list (vlax-ename->vla-object entity) height)))

(defun bww:plan (jobs model-owner / valid rows row wall holes hole result used)
  (setq valid (and (listp jobs) jobs (<= (length jobs) 100)))
  (foreach row jobs
    (if (and valid (listp row) (= (length row) 3)
             (setq wall (bww:profile (car row) (cadr row) model-owner))
             (not (member (strcase (car row)) used))
             (listp (caddr row)))
      (progn
        (setq used (cons (strcase (car row)) used) holes nil)
        (foreach hole (caddr row)
          (if (and valid (listp hole) (= (length hole) 2)
                   (setq result (bww:profile (car hole) (cadr hole) model-owner))
                   (/= (strcase (car hole)) (strcase (car row))))
            (setq holes (cons result holes))
            (setq valid nil)))
        (setq rows (cons (list wall (reverse holes)) rows)))
      (setq valid nil)))
  (if valid (reverse rows)))

(defun bww:delete (entity)
  (vl-catch-all-apply 'vla-Delete (list entity)))

(defun bww:extrude (space profile / clone objects regions region solid)
  ;; AddRegion may consume its input. Pass a tracked copy, never the source.
  (setq clone (vla-Copy (car profile))
        bww-created (cons clone bww-created)
        objects (vlax-make-safearray vlax-vbObject '(0 . 0)))
  (vlax-safearray-put-element objects 0 clone)
  (setq regions
    (vlax-safearray->list (vlax-variant-value (vla-AddRegion space objects))))
  (setq bww-created (append regions bww-created))
  (if (= (length regions) 1)
    (progn
      (setq region (car regions)
            solid (vla-AddExtrudedSolid space region (cadr profile) 0.0)
            bww-created (cons solid bww-created))
      (bww:delete region)
      (bww:delete clone)
      solid)))

(defun bww:build (space layer rows / valid row wall hole cutter prior current handles)
  (setq valid T)
  (foreach row rows
    (if valid
      (if (setq wall (bww:extrude space (car row)))
        (progn
          (vla-put-Layer wall layer)
          (vla-put-Color wall 256)
          (foreach hole (cadr row)
            (if valid
              (if (setq cutter (bww:extrude space hole))
                (progn
                  (setq prior (vla-get-Volume wall))
                  (vla-Boolean wall 2 cutter)
                  (setq current (vla-get-Volume wall))
                  (bww:delete cutter)
                  (if (or (<= current 0.00000001)
                          (>= current (- prior 0.00000001)))
                    (progn
                      (prompt "\nOpening did not cut its wall.")
                      (setq valid nil))))
                (setq valid nil))))
          (if valid (setq handles (cons (vla-get-Handle wall) handles))))
        (setq valid nil))))
  (if valid (reverse handles)))

(defun c:BWEXTRUDEWALLS (layer jobs / doc space output model-owner rows undo result bww-created item)
  (vl-load-com)
  (setq undo (getvar "UNDOCTL")
        doc (vla-get-ActiveDocument (vlax-get-acad-object))
        space (vla-get-ModelSpace doc)
        model-owner (vlax-vla-object->ename space))
  (cond
    ((or (/= (getvar "TILEMODE") 1) (/= 1 (logand undo 1)) (/= 0 (logand undo 10)))
     (prompt "\nUse model space with Undo enabled and no open Undo group.")
     nil)
    ((or (not (eq (type layer) 'STR))
         (not (setq output (tblsearch "LAYER" layer)))
         (/= 0 (logand 21 (cdr (assoc 70 output)))))
     (prompt "\nThe output layer must exist, be local, unlocked and thawed.")
     nil)
    ((not (and (listp jobs)
               (setq rows (bww:plan jobs model-owner))))
     (prompt "\nInvalid wall or opening profiles. Use closed WCS XY model-space polylines with positive heights.")
     nil)
    (T
     (vla-StartUndoMark doc)
     (setq result
       (vl-catch-all-apply 'bww:build (list space layer rows)))
     (if (or (vl-catch-all-error-p result) (null result))
       (progn
         (foreach item bww-created (bww:delete item))
         (if (vl-catch-all-error-p result)
           (prompt (strcat "\nWall modeling error: " (vl-catch-all-error-message result))))
         (setq result nil)))
     (vla-EndUndoMark doc)
     (if result
       (prompt (strcat "\n3D solids created: " (itoa (length result)))))
     result)))
