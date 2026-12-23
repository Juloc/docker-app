-- docker app, decision 217: an icon of a source may be the SVG that the app writes itself from the foreign one (never the foreign file).
alter table app_source_assets drop constraint app_source_assets_content_type_check;
alter table app_source_assets add constraint app_source_assets_content_type_check check (content_type in ('image/png', 'image/webp', 'image/jpeg', 'image/svg+xml'));
