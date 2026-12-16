-- Read the same export used in editor round-trip tests (mounted by Compose).
\set event `cat /event.json`
BEGIN;

CREATE TEMP TABLE demo_landings (
    id uuid PRIMARY KEY,
    slug text UNIQUE NOT NULL,
    owner text NOT NULL,
    title text NOT NULL,
    published boolean NOT NULL
) ON COMMIT DROP;

INSERT INTO demo_landings VALUES
    ('f5e40c57-d0ad-495a-b534-4aa374ec59a1', 'seed-course', 'partner-a', 'Летний курс Python', true),
    ('f5e40c57-d0ad-495a-b534-4aa374ec59a2', 'seed-draft', 'partner-a', 'Введение в C#', false),
    ('f5e40c57-d0ad-495a-b534-4aa374ec59a3', 'seed-partner-b', 'partner-b', 'Дизайн интерфейсов', true),
    ('f5e40c57-d0ad-495a-b534-4aa374ec59a4', 'seed-event', 'partner-a', 'IT-фестиваль для детей', true);

-- Refuse to replace a page whose ID belongs to a different record.
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM demo_landings d JOIN landings l ON l."Id" = d.id
        WHERE l."Slug" <> d.slug OR l."PartnerId" <> d.owner
    ) THEN
        RAISE EXCEPTION 'A seed ID belongs to a different landing';
    END IF;
END;
$$;

INSERT INTO landings ("Id", "Slug", "PartnerId", "Draft", "Revision", "PublishedRevision", "UpdatedAt")
SELECT id, slug, owner,
    CASE WHEN slug = 'seed-event' THEN :'event'::jsonb
    ELSE jsonb_build_object(
        'app', 'lp-editor', 'version', 2, 'name', title, 'type', 'course',
        'siteStyle', jsonb_build_object(
            'accentColor', CASE WHEN owner = 'partner-b' THEN '#0369A1' ELSE '#7C3AED' END,
            'backgroundColor', '#FFFFFF', 'headingFont', 'Onest', 'bodyFont', 'Golos Text', 'borderRadius', 8),
        'blocks', jsonb_build_array(
            jsonb_build_object(
                'id', 'intro', 'type', 'cover', 'layout', 'split', 'theme', 'light', 'spacing', 'normal',
                'showImage', false, 'hidden', false, 'offsets', '{}'::jsonb,
                'sizes', '{"primaryButton":{"base":{"width":"100%"},"md":{"width":"240px"},"lg":{"width":"280px"}}}'::jsonb,
                'content', jsonb_build_object(
                    'eyebrow', '<p>Занятия онлайн</p>', 'title', '<p>' || title || '</p>',
                    'subtitle', '<p>Попробуйте первое занятие бесплатно.</p>',
                    'primaryButton', '<p>Записаться</p>')),
            jsonb_build_object(
                'id', 'offer', 'type', 'promo', 'segments', jsonb_build_array('member'),
                'content', jsonb_build_object('title', '<p>Скидка для участников школы</p>')),
            jsonb_build_object(
                'id', 'future', 'type', 'heading', 'hidden', true,
                'content', jsonb_build_object('title', '<p>Расписание следующего потока</p>'))
        )
    ) END,
    1, NULL, CURRENT_TIMESTAMP
FROM demo_landings
ON CONFLICT ("Id") DO UPDATE
SET "Draft" = EXCLUDED."Draft", "Revision" = landings."Revision" + 1,
    "PublishedRevision" = NULL, "UpdatedAt" = EXCLUDED."UpdatedAt";

INSERT INTO landing_publications ("LandingId", "Revision", "Content", "PublishedAt")
SELECT l."Id", l."Revision", l."Draft", CURRENT_TIMESTAMP
FROM landings l JOIN demo_landings d ON l."Id" = d.id AND d.published;

UPDATE landings l
SET "PublishedRevision" = l."Revision"
FROM demo_landings d WHERE l."Id" = d.id AND d.published;

-- Simulate an edit after publication without altering the source export or snapshot.
UPDATE landings l
SET "Draft" = jsonb_set(
        jsonb_set(l."Draft", '{blocks,0,content,title}', '"<p>IT-фестиваль<br>обновлённая программа</p>"'),
        '{siteStyle,accentColor}', '"#2563EB"'),
    "Revision" = l."Revision" + 1
FROM demo_landings d WHERE d.id = l."Id" AND d.slug = 'seed-event';

SELECT l."Slug", l."Id", l."PartnerId", l."Revision", l."PublishedRevision"
FROM landings l JOIN demo_landings d ON l."Id" = d.id ORDER BY l."Slug";

COMMIT;
