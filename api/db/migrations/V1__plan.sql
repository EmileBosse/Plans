-- Plans : dessins partages dans la compagnie (doc/architecture.md, section 8).
--
-- Base « apps », schema « plan ». Sur Supabase le schema est cree d'avance et appartient au
-- role plan_api (section 8.7) ; en local, Evolve le cree (Database:Schema). La table changelog
-- d'Evolve vit dans le meme schema : chaque objet ci-dessous est donc qualifie.
--
-- Ne jamais modifier ce script une fois applique : ajouter un V2.

-- Revision de synchro : prise par l'API (nextval) juste avant chaque ecriture. Une seule
-- sequence pour le schema : le curseur d'un client est un simple nombre.
CREATE SEQUENCE plan.revision_seq AS bigint START WITH 1 INCREMENT BY 1;

CREATE TABLE plan.dessin (
    -- Compagnie du jeton (claim tid). Jamais fournie par le client.
    tenant_id       uuid          NOT NULL,
    -- Identifiant choisi par l'app (les dessins locaux en ont deja un).
    id              varchar(64)   NOT NULL,
    nom             text          NOT NULL,
    -- Dates de l'appareil : creation et derniere modification par l'utilisateur.
    cree_le         timestamptz   NOT NULL,
    edite_le        timestamptz   NOT NULL,
    -- Elements du dessin (photos importees comprises, en data URL) : 40 Mo au plus.
    objs            jsonb         NOT NULL DEFAULT '[]'::jsonb,
    -- Apercu JPEG en data URL, affiche dans « Mes dessins ».
    vignette        text,
    -- Taille de objs en octets, pour la liste qui ne renvoie pas objs.
    taille          integer       NOT NULL DEFAULT 0,
    -- Claim name du jeton au moment de l'ecriture (sub en complement).
    auteur          text          NOT NULL,
    auteur_id       uuid,
    modifie_par     text          NOT NULL,
    modifie_par_id  uuid,
    -- Synchro : revision croissante, horloge serveur, pierre tombale.
    revision        bigint        NOT NULL,
    modifie_le      timestamptz   NOT NULL,
    supprime_le     timestamptz,

    CONSTRAINT pk_dessin PRIMARY KEY (tenant_id, id),
    CONSTRAINT ck_dessin_id CHECK (id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_dessin_objs CHECK (jsonb_typeof(objs) = 'array'),
    CONSTRAINT ck_dessin_taille CHECK (taille >= 0)
);

-- Tirage : GET /dessins?depuis=N lit les revisions > N de la compagnie, dans l'ordre.
CREATE UNIQUE INDEX ix_dessin_tenant_revision ON plan.dessin (tenant_id, revision);

COMMENT ON TABLE plan.dessin IS 'Dessins de Plans, partages dans la compagnie ; le dernier enregistrement gagne.';
COMMENT ON COLUMN plan.dessin.revision IS 'nextval(plan.revision_seq) pris juste avant l''ecriture ; curseur de synchro.';
COMMENT ON COLUMN plan.dessin.modifie_le IS 'Horloge serveur de la derniere ecriture (regle des 5 secondes du curseur).';
COMMENT ON COLUMN plan.dessin.supprime_le IS 'Pierre tombale : objs et vignette sont vides, la ligne reste pour la synchro.';
