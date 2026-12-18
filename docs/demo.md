# Démonstration de CertSight

Ce scénario utilise uniquement des noms publics ou réservés et ne contient ni secret ni donnée client. Les contrôles réels nécessitent un accès réseau sortant et peuvent varier selon les services externes. Utiliser une installation de démonstration, pas une base de production.

## Préparation

1. Installer la pile Docker Compose selon [deployment.md](deployment.md). Créer le premier compte MSP et se connecter avec son administrateur. Dans **Paramètres**, cocher **Surveiller le site web** et enregistrer.
2. Dans **Organisations**, créer `Démo Alpha` et `Démo Bêta`.
3. Dans **Domaines**, ajouter les données suivantes, avec le port `443` :

   | Organisation | Domaine | Usage |
   |---|---|---|
   | Démo Alpha | `example.com` | Contrôles publics SSL/TLS, DNS et RDAP |
   | Démo Alpha | `service.invalid` | Échec de résolution et alerte d'échecs répétés |
   | Démo Bêta | `iana.org` | Second client et domaine public |

4. Dans **Paramètres → Notifications → Configurer le serveur SMTP**, enregistrer les paramètres d'un serveur de démonstration accessible, puis envoyer un e-mail de test à une boîte de test sous votre contrôle. Actualiser la page jusqu'à voir **Dernier test : envoyé** et vérifier la réception dans cette boîte.
5. Dans **Organisations → Destinataires**, saisir cette même adresse de test pour `Démo Alpha`. Ne pas utiliser de données client ni de destinataire fictif pour un envoi réel.

## Scénario

1. Ouvrir **Domaines**, puis **Tout vérifier maintenant**. Vérifier que les trois domaines figurent dans la liste et que `service.invalid` devient **Injoignable**. Les deux autres résultats dépendent de la disponibilité du réseau et des services publics.
2. Ouvrir le détail de `example.com`. Consulter la **Note globale** et les points retirés, puis les sections SSL/TLS, DNS, Enregistrement et Site web ; si le registre ne fournit pas de date d'expiration, l'interface indique **Non disponible**. Après plusieurs contrôles, la section **Évolution** trace les jours restants et le temps de réponse.
3. Sur `service.invalid`, lancer **Tout vérifier** deux fois de plus. Dans **Alertes**, constater l'alerte d'échecs répétés, puis la prendre en charge. La liste ne contient qu'une alerte non résolue de ce type pour ce domaine. Vérifier la réception d'un e-mail d'ouverture dans la boîte de test ; les contrôles suivants sans escalade ne produisent pas de nouvel e-mail.
4. Dans **Utilisateurs**, créer un utilisateur client de démonstration rattaché uniquement à `Démo Alpha`. Se connecter avec ce compte et changer son mot de passe initial : il voit les domaines et les alertes de `Démo Alpha`, mais pas `iana.org` de `Démo Bêta`.
5. Se reconnecter en administrateur et consulter la bannière du Worker et le tableau de bord. Le Worker doit être actif ; les derniers résultats, la répartition des notes et les alertes sont affichés. Ouvrir **État du service** pour montrer l'administration du serveur dans le Web.

Les domaines et utilisateurs de démonstration peuvent ensuite être supprimés depuis l'interface.
