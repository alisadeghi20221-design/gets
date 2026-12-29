-- Ensures the running UAMS instance has the WEBGIS subsystem and activity nodes
-- expected by products/webgis. Safe to run repeatedly (idempotent).
DO $$
DECLARE
    sub_id uuid;
    root_id uuid;
    root_path text;
    perm text;
    perm_id uuid;
    idx int := 0;
    perms text[] := ARRAY[
        'WebGIS.Login', 'Login',
        'WebGIS.Map.View', 'WebGIS.Map.Profiles', 'WebGIS.Map.Basemaps', 'WebGIS.Map.Print',
        'WebGIS.Equipment.View', 'WebGIS.Equipment.Create', 'WebGIS.Equipment.Update', 'WebGIS.Equipment.Delete',
        'WebGIS.Versioning.EditPrivate', 'WebGIS.Versioning.Reconcile', 'WebGIS.Versioning.Post',
        'WebGIS.Templates.Execute', 'WebGIS.Templates.Manage',
        'WebGIS.Reports.Run', 'WebGIS.Reports.Manage',
        'WebGIS.Dashboards.View', 'WebGIS.Dashboards.Manage',
        'WebGIS.Administration.Layers', 'WebGIS.Administration.SystemProfile', 'WebGIS.Administration.Settings',
        'WebGIS.Devices.Manage', 'WebGIS.Overlays.Manage', 'WebGIS.Field.Review', 'WebGIS.Field.Import',
        'WebGIS.Areas', 'WebGIS.Areas.AM-01', 'WebGIS.Areas.AM-02', 'WebGIS.Areas.AM-03'
    ];
BEGIN
    SELECT id INTO sub_id FROM applications.subsystems WHERE normalized_code = 'webgis';
    IF sub_id IS NULL THEN
        sub_id := gen_random_uuid();
        root_id := gen_random_uuid();
        root_path := 'n' || replace(root_id::text, '-', '');
        INSERT INTO applications.subsystems (id, code, normalized_code, title, requires_editor, created_at_utc, updated_at_utc)
        VALUES (sub_id, 'WEBGIS', 'webgis', 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', true, now(), now());
        INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
        VALUES (root_id, sub_id, NULL, 'WEBGIS', 'webgis', 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', 'WebGIS', true, false, 0, root_path::ltree, false, now(), now());
        UPDATE applications.subsystems SET root_activity_id = root_id WHERE id = sub_id;
        FOREACH perm IN ARRAY perms LOOP
            idx := idx + 1;
            perm_id := gen_random_uuid();
            INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
            VALUES (perm_id, sub_id, root_id, perm, lower(perm), perm, 'WebGIS', true, perm = 'Login', idx, (root_path || '.n' || replace(perm_id::text, '-', ''))::ltree, false, now(), now());
        END LOOP;
        RAISE NOTICE 'Seeded WEBGIS subsystem %', sub_id;
    ELSE
        -- Add any permission nodes missing from an older/partial subsystem.
        SELECT id, path::text INTO root_id, root_path FROM applications.activities WHERE subsystem_id = sub_id AND parent_id IS NULL ORDER BY created_at_utc LIMIT 1;
        IF root_id IS NOT NULL THEN
            FOREACH perm IN ARRAY perms LOOP
                IF NOT EXISTS (SELECT 1 FROM applications.activities WHERE subsystem_id = sub_id AND normalized_code = lower(perm)) THEN
                    idx := idx + 1;
                    perm_id := gen_random_uuid();
                    INSERT INTO applications.activities (id, subsystem_id, parent_id, code, normalized_code, title, category, is_enabled, is_login_activity, sort_order, path, is_regional, created_at_utc, updated_at_utc)
                    VALUES (perm_id, sub_id, root_id, perm, lower(perm), perm, 'WebGIS', true, perm = 'Login', idx, (root_path || '.n' || replace(perm_id::text, '-', ''))::ltree, false, now(), now());
                END IF;
            END LOOP;
            UPDATE applications.subsystems SET root_activity_id = root_id WHERE id = sub_id AND root_activity_id IS NULL;
        END IF;
    END IF;
    -- Repair titles if the script was previously piped through a non-UTF-8 Windows shell.
    UPDATE applications.activities
       SET title = 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', updated_at_utc = now()
     WHERE subsystem_id = sub_id AND parent_id IS NULL AND code = 'WEBGIS';
    UPDATE applications.subsystems
       SET title = 'سامانه عملیات مکانی شبکه انتقال برق (WebGIS)', updated_at_utc = now()
     WHERE id = sub_id;
END $$;
