-- Ensures the running UAMS instance has the WEBGIS subsystem and the per-area,
-- per-layer activity tree expected by products/webgis. Safe to run repeatedly.
-- Apply with `psql -f` or copy the file into the database container; avoid piping
-- it through a non-UTF-8 Windows shell, which would corrupt Persian titles.
--
-- Tree shape:
-- WEBGIS
--   ├─ general permissions (map, reports, dashboards, templates, ...)
--   ├─ WebGIS.Areas.AM-01 (امور مرکزی تهران)
--   │    └─ WebGIS.Areas.AM-01.Layers.towers (دکل‌های انتقال)
--   │         ├─ ...View  (مشاهده)
--   │         ├─ ...Create (درج)
--   │         ├─ ...Update (ویرایش)
--   │         └─ ...Delete (حذف)
--   └─ ... the same for other areas and layers
DO $$
DECLARE
    sub_id uuid;
    root_id uuid;
    root_path text;
    perm_id uuid;
    pnode_id uuid;
    area_node_id uuid;
    perm text;
    perm_title text;
    area_code text;
    area_title text;
    layer_code text;
    layer_title text;
    full_layer_code text;
    full_action_code text;
    action_code text;
    action_title text;
    idx int;
    a_idx int;
    l_idx int;
    act_idx int;
    general_codes text[] := ARRAY[
        'WebGIS.Login', 'Login',
        'WebGIS.Map.View', 'WebGIS.Map.Profiles', 'WebGIS.Map.Basemaps', 'WebGIS.Map.Print',
        'WebGIS.Versioning.EditPrivate', 'WebGIS.Versioning.Reconcile', 'WebGIS.Versioning.Post',
        'WebGIS.Templates.Execute', 'WebGIS.Templates.Manage',
        'WebGIS.Reports.Run', 'WebGIS.Reports.Manage',
        'WebGIS.Dashboards.View', 'WebGIS.Dashboards.Manage',
        'WebGIS.Administration.Layers', 'WebGIS.Administration.SystemProfile', 'WebGIS.Administration.Settings',
        'WebGIS.Devices.Manage', 'WebGIS.Overlays.Manage', 'WebGIS.Field.Review', 'WebGIS.Field.Import'
    ];
    general_titles text[] := ARRAY[
        'ورود به WebGIS', 'ورود',
        'مشاهده نقشه', 'مدیریت پروفایل‌های نقشه', 'انتخاب نقشه پایه', 'چاپ نقشه',
        'ویرایش در نسخه خصوصی', 'همگام‌سازی نسخه خصوصی', 'ثبت و انتشار نسخه',
        'استفاده از قالب درج', 'مدیریت قالب‌های درج',
        'اجرای گزارش‌ها', 'مدیریت گزارش‌ها',
        'مشاهده داشبوردها', 'مدیریت داشبوردها',
        'مدیریت لایه‌ها و نقشه پایه', 'مدیریت پروفایل سیستمی', 'تنظیمات WebGIS',
        'مدیریت دستگاه‌های سیار', 'مدیریت هم‌پوشانی‌ها', 'بررسی داده‌های میدانی', 'ورود داده‌های میدانی'
    ];
    area_codes text[] := ARRAY['WebGIS.Areas.AM-01', 'WebGIS.Areas.AM-02', 'WebGIS.Areas.AM-03'];
    area_titles text[] := ARRAY['امور مرکزی تهران', 'امور شرق تهران', 'امور غرب تهران'];
    layer_codes text[] := ARRAY['towers', 'lines', 'substations', 'transformers'];
    layer_titles text[] := ARRAY['دکل‌های انتقال', 'خطوط انتقال هوایی', 'پست‌های انتقال', 'ترانسفورماتورهای قدرت'];
    action_codes text[] := ARRAY['View', 'Create', 'Update', 'Delete'];
    action_titles text[] := ARRAY['مشاهده', 'درج', 'ویرایش', 'حذف'];
BEGIN
    SELECT id INTO sub_id FROM applications.subsystems WHERE normalized_code = 'webgis';
    IF sub_id IS NULL THEN
        sub_id := gen_random_uuid();
        INSERT INTO applications.subsystems (id, code, normalized_code, title, requires_editor, created_at_utc, updated_at_utc)
        VALUES (sub_id, 'WEBGIS', 'webgis', 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', true, now(), now());
    END IF;

    SELECT id, path::text INTO root_id, root_path FROM applications.activities
     WHERE subsystem_id = sub_id AND parent_id IS NULL ORDER BY created_at_utc LIMIT 1;
    IF root_id IS NULL THEN
        root_id := gen_random_uuid();
        INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
        VALUES (root_id, sub_id, NULL, 'WEBGIS', 'webgis', 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', 'WebGIS', true, false, 0, ('n' || replace(root_id::text, '-', ''))::ltree, false, now(), now());
    END IF;
    UPDATE applications.subsystems
       SET title = 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', root_activity_id = root_id, updated_at_utc = now()
     WHERE id = sub_id;
    UPDATE applications.activities
       SET title = 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', updated_at_utc = now()
     WHERE id = root_id;

    -- 1) General (subsystem-wide) permissions directly under the root.
    FOR idx IN 1..array_length(general_codes, 1) LOOP
        perm := general_codes[idx];
        perm_title := general_titles[idx];
        SELECT id INTO perm_id FROM applications.activities WHERE subsystem_id = sub_id AND normalized_code = lower(perm) LIMIT 1;
        IF perm_id IS NULL THEN
            perm_id := gen_random_uuid();
            INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
            VALUES (perm_id, sub_id, root_id, perm, lower(perm), perm_title, 'WebGIS', true, perm = 'Login', idx, root_path::ltree, false, now(), now());
        ELSE
            UPDATE applications.activities SET title = perm_title, category = 'WebGIS', is_enabled = true, is_login_activity = (perm = 'Login'), sort_order = idx, updated_at_utc = now() WHERE id = perm_id;
        END IF;
    END LOOP;

    -- 2) Area -> layer -> action nodes. Existing area nodes stay under the root
    --    (UAMS forbids reparenting existing activity rows).
    -- Remove previously generated descendants so the subtree is always rebuilt cleanly.
    LOOP
        DELETE FROM applications.activities a
         WHERE a.subsystem_id = sub_id
           AND a.normalized_code LIKE 'webgis.areas.%.layers.%'
           AND NOT EXISTS (SELECT 1 FROM applications.activities c WHERE c.parent_id = a.id);
        EXIT WHEN NOT FOUND;
    END LOOP;
    idx := 100;
    FOR a_idx IN 1..array_length(area_codes, 1) LOOP
        area_code := area_codes[a_idx];
        area_title := area_titles[a_idx];
        SELECT id INTO pnode_id FROM applications.activities WHERE subsystem_id = sub_id AND normalized_code = lower(area_code) LIMIT 1;
        IF pnode_id IS NULL THEN
            pnode_id := gen_random_uuid();
            INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
            VALUES (pnode_id, sub_id, root_id, area_code, lower(area_code), area_title, 'WebGIS', true, false, idx, root_path::ltree, false, now(), now());
        ELSE
            UPDATE applications.activities SET title = area_title, category = 'WebGIS', is_enabled = true, is_login_activity = false, sort_order = idx, updated_at_utc = now() WHERE id = pnode_id;
        END IF;
        area_node_id := pnode_id;

        FOR l_idx IN 1..array_length(layer_codes, 1) LOOP
            layer_code := layer_codes[l_idx];
            layer_title := layer_titles[l_idx];
            full_layer_code := area_code || '.Layers.' || layer_code;
            SELECT id INTO perm_id FROM applications.activities WHERE subsystem_id = sub_id AND normalized_code = lower(full_layer_code) LIMIT 1;
            IF perm_id IS NULL THEN
                perm_id := gen_random_uuid();
                INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
                VALUES (perm_id, sub_id, area_node_id, full_layer_code, lower(full_layer_code), layer_title, 'WebGIS', true, false, l_idx, root_path::ltree, false, now(), now());
            ELSE
                UPDATE applications.activities SET title = layer_title, category = 'WebGIS', is_enabled = true, is_login_activity = false, sort_order = l_idx, updated_at_utc = now() WHERE id = perm_id;
            END IF;
            layer_code := perm_id::text; -- reuse variable to carry the layer node id

            FOR act_idx IN 1..array_length(action_codes, 1) LOOP
                action_code := action_codes[act_idx];
                action_title := action_titles[act_idx];
                full_action_code := full_layer_code || '.' || action_code;
                SELECT id INTO pnode_id FROM applications.activities WHERE subsystem_id = sub_id AND normalized_code = lower(full_action_code) LIMIT 1;
                IF pnode_id IS NULL THEN
                    pnode_id := gen_random_uuid();
                    INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
                    VALUES (pnode_id, sub_id, layer_code::uuid, full_action_code, lower(full_action_code), action_title, 'WebGIS', true, false, act_idx, root_path::ltree, false, now(), now());
                ELSE
                    UPDATE applications.activities SET title = action_title, category = 'WebGIS', is_enabled = true, is_login_activity = false, sort_order = act_idx, updated_at_utc = now() WHERE id = pnode_id;
                END IF;
            END LOOP;
            -- restore the code variable for the next layer iteration
            layer_code := layer_codes[l_idx];
        END LOOP;
        idx := idx + 1;
    END LOOP;

    -- 3) Remove deprecated flat grants and the old WebGIS.Areas folder; access is now
    --    granted on each area/layer/action node (or an area/layer node with descendants).
    DELETE FROM applications.activities
     WHERE subsystem_id = sub_id
       AND normalized_code IN (
           'webgis.equipment.view', 'webgis.equipment.create', 'webgis.equipment.update', 'webgis.equipment.delete',
           'webgis.areas'
       );

    -- 4) Force UAMS to recompute effective permissions for this subsystem.
    DELETE FROM "authorization".effective_access WHERE subsystem_id = sub_id;
END $$;
