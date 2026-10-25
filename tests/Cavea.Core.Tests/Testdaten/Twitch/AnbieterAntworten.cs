namespace Cavea.Core.Tests.Testdaten.Twitch;

/// <summary>
/// Echte Antworten der Emote-Anbieter, abgerufen am 25.10.2026 und auf wenige Emotes gekürzt.
/// Als Konstanten abgelegt, damit die Testdaten ohne Änderung der Projektdatei mitkompiliert werden.
/// </summary>
internal static class AnbieterAntworten
{
    /// <summary><c>GET https://7tv.io/v3/emote-sets/global</c></summary>
    public const string SiebenTvGlobal = """
        {
          "id": "01GD17VE2R000E0RPNH2V9Z16G",
          "name": "Halloween Global Emotes",
          "flags": 0,
          "emotes": [
            {
              "id": "01FGH8NE3800064MEQW00DNBNG",
              "name": "reckH",
              "flags": 0,
              "data": {
                "id": "01FGH8NE3800064MEQW00DNBNG",
                "name": "reckH",
                "flags": 0,
                "animated": false,
                "host": {
                  "url": "//cdn.7tv.app/emote/01FGH8NE3800064MEQW00DNBNG",
                  "files": [
                    {
                      "name": "1x.webp",
                      "static_name": "1x.webp",
                      "width": 32,
                      "height": 32,
                      "frame_count": 1,
                      "format": "WEBP"
                    },
                    {
                      "name": "2x.webp",
                      "static_name": "2x.webp",
                      "width": 64,
                      "height": 64,
                      "frame_count": 1,
                      "format": "WEBP"
                    },
                    {
                      "name": "3x.webp",
                      "static_name": "3x.webp",
                      "width": 96,
                      "height": 96,
                      "frame_count": 1,
                      "format": "WEBP"
                    },
                    {
                      "name": "4x.webp",
                      "static_name": "4x.webp",
                      "width": 128,
                      "height": 128,
                      "frame_count": 1,
                      "format": "WEBP"
                    },
                    {
                      "name": "1x.avif",
                      "static_name": "1x.avif",
                      "width": 32,
                      "height": 32,
                      "frame_count": 1,
                      "format": "AVIF"
                    },
                    {
                      "name": "2x.avif",
                      "static_name": "2x.avif",
                      "width": 64,
                      "height": 64,
                      "frame_count": 1,
                      "format": "AVIF"
                    },
                    {
                      "name": "3x.avif",
                      "static_name": "3x.avif",
                      "width": 96,
                      "height": 96,
                      "frame_count": 1,
                      "format": "AVIF"
                    },
                    {
                      "name": "4x.avif",
                      "static_name": "4x.avif",
                      "width": 128,
                      "height": 128,
                      "frame_count": 1,
                      "format": "AVIF"
                    },
                    {
                      "name": "1x.png",
                      "static_name": "1x.png",
                      "width": 32,
                      "height": 32,
                      "frame_count": 1,
                      "format": "PNG"
                    },
                    {
                      "name": "2x.png",
                      "static_name": "2x.png",
                      "width": 64,
                      "height": 64,
                      "frame_count": 1,
                      "format": "PNG"
                    },
                    {
                      "name": "3x.png",
                      "static_name": "3x.png",
                      "width": 96,
                      "height": 96,
                      "frame_count": 1,
                      "format": "PNG"
                    },
                    {
                      "name": "4x.png",
                      "static_name": "4x.png",
                      "width": 128,
                      "height": 128,
                      "frame_count": 1,
                      "format": "PNG"
                    }
                  ]
                }
              }
            },
            {
              "id": "01GCMQJGB0000D8ZK13J8KVCDX",
              "name": "PepePls",
              "flags": 0,
              "data": {
                "id": "01GCMQJGB0000D8ZK13J8KVCDX",
                "name": "PepePls",
                "flags": 0,
                "animated": true,
                "host": {
                  "url": "//cdn.7tv.app/emote/01GCMQJGB0000D8ZK13J8KVCDX",
                  "files": [
                    {
                      "name": "1x.webp",
                      "static_name": "1x_static.webp",
                      "width": 22,
                      "height": 32,
                      "frame_count": 40,
                      "format": "WEBP"
                    },
                    {
                      "name": "2x.webp",
                      "static_name": "2x_static.webp",
                      "width": 44,
                      "height": 64,
                      "frame_count": 40,
                      "format": "WEBP"
                    },
                    {
                      "name": "3x.webp",
                      "static_name": "3x_static.webp",
                      "width": 66,
                      "height": 96,
                      "frame_count": 40,
                      "format": "WEBP"
                    },
                    {
                      "name": "4x.webp",
                      "static_name": "4x_static.webp",
                      "width": 88,
                      "height": 128,
                      "frame_count": 40,
                      "format": "WEBP"
                    },
                    {
                      "name": "1x.avif",
                      "static_name": "1x_static.avif",
                      "width": 22,
                      "height": 32,
                      "frame_count": 40,
                      "format": "AVIF"
                    },
                    {
                      "name": "2x.avif",
                      "static_name": "2x_static.avif",
                      "width": 44,
                      "height": 64,
                      "frame_count": 40,
                      "format": "AVIF"
                    },
                    {
                      "name": "3x.avif",
                      "static_name": "3x_static.avif",
                      "width": 66,
                      "height": 96,
                      "frame_count": 40,
                      "format": "AVIF"
                    },
                    {
                      "name": "4x.avif",
                      "static_name": "4x_static.avif",
                      "width": 88,
                      "height": 128,
                      "frame_count": 40,
                      "format": "AVIF"
                    },
                    {
                      "name": "1x.gif",
                      "static_name": "1x_static.gif",
                      "width": 22,
                      "height": 32,
                      "frame_count": 40,
                      "format": "GIF"
                    },
                    {
                      "name": "2x.gif",
                      "static_name": "2x_static.gif",
                      "width": 44,
                      "height": 64,
                      "frame_count": 40,
                      "format": "GIF"
                    },
                    {
                      "name": "3x.gif",
                      "static_name": "3x_static.gif",
                      "width": 66,
                      "height": 96,
                      "frame_count": 40,
                      "format": "GIF"
                    },
                    {
                      "name": "4x.gif",
                      "static_name": "4x_static.gif",
                      "width": 88,
                      "height": 128,
                      "frame_count": 40,
                      "format": "GIF"
                    }
                  ]
                }
              }
            },
            {
              "id": "01FSNK0GP000038GDBZ91HT6SQ",
              "name": "PETPET",
              "flags": 1,
              "data": {
                "id": "01FSNK0GP000038GDBZ91HT6SQ",
                "name": "PETPET",
                "flags": 256,
                "animated": true,
                "host": {
                  "url": "//cdn.7tv.app/emote/01FSNK0GP000038GDBZ91HT6SQ",
                  "files": [
                    {
                      "name": "1x.webp",
                      "static_name": "1x_static.webp",
                      "width": 32,
                      "height": 32,
                      "frame_count": 5,
                      "format": "WEBP"
                    },
                    {
                      "name": "2x.webp",
                      "static_name": "2x_static.webp",
                      "width": 64,
                      "height": 64,
                      "frame_count": 5,
                      "format": "WEBP"
                    },
                    {
                      "name": "3x.webp",
                      "static_name": "3x_static.webp",
                      "width": 96,
                      "height": 96,
                      "frame_count": 5,
                      "format": "WEBP"
                    },
                    {
                      "name": "4x.webp",
                      "static_name": "4x_static.webp",
                      "width": 128,
                      "height": 128,
                      "frame_count": 5,
                      "format": "WEBP"
                    },
                    {
                      "name": "1x.avif",
                      "static_name": "1x_static.avif",
                      "width": 32,
                      "height": 32,
                      "frame_count": 5,
                      "format": "AVIF"
                    },
                    {
                      "name": "2x.avif",
                      "static_name": "2x_static.avif",
                      "width": 64,
                      "height": 64,
                      "frame_count": 5,
                      "format": "AVIF"
                    },
                    {
                      "name": "3x.avif",
                      "static_name": "3x_static.avif",
                      "width": 96,
                      "height": 96,
                      "frame_count": 5,
                      "format": "AVIF"
                    },
                    {
                      "name": "4x.avif",
                      "static_name": "4x_static.avif",
                      "width": 128,
                      "height": 128,
                      "frame_count": 5,
                      "format": "AVIF"
                    },
                    {
                      "name": "1x.gif",
                      "static_name": "1x_static.gif",
                      "width": 32,
                      "height": 32,
                      "frame_count": 5,
                      "format": "GIF"
                    },
                    {
                      "name": "2x.gif",
                      "static_name": "2x_static.gif",
                      "width": 64,
                      "height": 64,
                      "frame_count": 5,
                      "format": "GIF"
                    },
                    {
                      "name": "3x.gif",
                      "static_name": "3x_static.gif",
                      "width": 96,
                      "height": 96,
                      "frame_count": 5,
                      "format": "GIF"
                    },
                    {
                      "name": "4x.gif",
                      "static_name": "4x_static.gif",
                      "width": 128,
                      "height": 128,
                      "frame_count": 5,
                      "format": "GIF"
                    }
                  ]
                }
              }
            }
          ]
        }
        """;

    /// <summary><c>GET https://7tv.io/v3/users/twitch/71092938</c></summary>
    public const string SiebenTvNutzer = """
        {
          "id": "71092938",
          "platform": "TWITCH",
          "username": "xqc",
          "display_name": "xQc",
          "emote_set_id": "01J9MMS2R800036CR40E1041ED",
          "emote_set": {
            "id": "01J9MMS2R800036CR40E1041ED",
            "name": "Halloween Emotes 2026",
            "emotes": [
              {
                "id": "01EZT9WTYR0002GHH6006GD23G",
                "name": "Thinking",
                "flags": 0,
                "data": {
                  "id": "01EZT9WTYR0002GHH6006GD23G",
                  "name": "Thinking",
                  "flags": 0,
                  "animated": false,
                  "host": {
                    "url": "//cdn.7tv.app/emote/01EZT9WTYR0002GHH6006GD23G",
                    "files": [
                      {
                        "name": "1x.webp",
                        "static_name": "1x.webp",
                        "width": 32,
                        "height": 32,
                        "frame_count": 1,
                        "format": "WEBP"
                      },
                      {
                        "name": "2x.webp",
                        "static_name": "2x.webp",
                        "width": 64,
                        "height": 64,
                        "frame_count": 1,
                        "format": "WEBP"
                      },
                      {
                        "name": "3x.webp",
                        "static_name": "3x.webp",
                        "width": 96,
                        "height": 96,
                        "frame_count": 1,
                        "format": "WEBP"
                      },
                      {
                        "name": "4x.webp",
                        "static_name": "4x.webp",
                        "width": 128,
                        "height": 128,
                        "frame_count": 1,
                        "format": "WEBP"
                      },
                      {
                        "name": "1x.avif",
                        "static_name": "1x.avif",
                        "width": 32,
                        "height": 32,
                        "frame_count": 1,
                        "format": "AVIF"
                      },
                      {
                        "name": "2x.avif",
                        "static_name": "2x.avif",
                        "width": 64,
                        "height": 64,
                        "frame_count": 1,
                        "format": "AVIF"
                      },
                      {
                        "name": "3x.avif",
                        "static_name": "3x.avif",
                        "width": 96,
                        "height": 96,
                        "frame_count": 1,
                        "format": "AVIF"
                      },
                      {
                        "name": "4x.avif",
                        "static_name": "4x.avif",
                        "width": 128,
                        "height": 128,
                        "frame_count": 1,
                        "format": "AVIF"
                      },
                      {
                        "name": "1x.png",
                        "static_name": "1x.png",
                        "width": 32,
                        "height": 32,
                        "frame_count": 1,
                        "format": "PNG"
                      },
                      {
                        "name": "2x.png",
                        "static_name": "2x.png",
                        "width": 64,
                        "height": 64,
                        "frame_count": 1,
                        "format": "PNG"
                      },
                      {
                        "name": "3x.png",
                        "static_name": "3x.png",
                        "width": 96,
                        "height": 96,
                        "frame_count": 1,
                        "format": "PNG"
                      },
                      {
                        "name": "4x.png",
                        "static_name": "4x.png",
                        "width": 128,
                        "height": 128,
                        "frame_count": 1,
                        "format": "PNG"
                      }
                    ]
                  }
                }
              },
              {
                "id": "01G3WEGZN0000ET2J0MQP5YJ0G",
                "name": "GAMBA",
                "flags": 0,
                "data": {
                  "id": "01G3WEGZN0000ET2J0MQP5YJ0G",
                  "name": "GAMBA",
                  "flags": 0,
                  "animated": true,
                  "host": {
                    "url": "//cdn.7tv.app/emote/01G3WEGZN0000ET2J0MQP5YJ0G",
                    "files": [
                      {
                        "name": "1x.webp",
                        "static_name": "1x_static.webp",
                        "width": 39,
                        "height": 32,
                        "frame_count": 102,
                        "format": "WEBP"
                      },
                      {
                        "name": "2x.webp",
                        "static_name": "2x_static.webp",
                        "width": 78,
                        "height": 64,
                        "frame_count": 105,
                        "format": "WEBP"
                      },
                      {
                        "name": "3x.webp",
                        "static_name": "3x_static.webp",
                        "width": 117,
                        "height": 96,
                        "frame_count": 105,
                        "format": "WEBP"
                      },
                      {
                        "name": "4x.webp",
                        "static_name": "4x_static.webp",
                        "width": 156,
                        "height": 128,
                        "frame_count": 105,
                        "format": "WEBP"
                      },
                      {
                        "name": "1x.avif",
                        "static_name": "1x_static.avif",
                        "width": 39,
                        "height": 32,
                        "frame_count": 105,
                        "format": "AVIF"
                      },
                      {
                        "name": "2x.avif",
                        "static_name": "2x_static.avif",
                        "width": 78,
                        "height": 64,
                        "frame_count": 105,
                        "format": "AVIF"
                      },
                      {
                        "name": "3x.avif",
                        "static_name": "3x_static.avif",
                        "width": 117,
                        "height": 96,
                        "frame_count": 105,
                        "format": "AVIF"
                      },
                      {
                        "name": "4x.avif",
                        "static_name": "4x_static.avif",
                        "width": 156,
                        "height": 128,
                        "frame_count": 105,
                        "format": "AVIF"
                      },
                      {
                        "name": "1x.gif",
                        "static_name": "1x_static.gif",
                        "width": 39,
                        "height": 32,
                        "frame_count": 105,
                        "format": "GIF"
                      },
                      {
                        "name": "2x.gif",
                        "static_name": "2x_static.gif",
                        "width": 78,
                        "height": 64,
                        "frame_count": 105,
                        "format": "GIF"
                      },
                      {
                        "name": "3x.gif",
                        "static_name": "3x_static.gif",
                        "width": 117,
                        "height": 96,
                        "frame_count": 105,
                        "format": "GIF"
                      },
                      {
                        "name": "4x.gif",
                        "static_name": "4x_static.gif",
                        "width": 156,
                        "height": 128,
                        "frame_count": 105,
                        "format": "GIF"
                      }
                    ]
                  }
                }
              },
              {
                "id": "01FG70GMPR00021TQRJX35KWP1",
                "name": "notL",
                "flags": 1,
                "data": {
                  "id": "01FG70GMPR00021TQRJX35KWP1",
                  "name": "notL",
                  "flags": 256,
                  "animated": true,
                  "host": {
                    "url": "//cdn.7tv.app/emote/01FG70GMPR00021TQRJX35KWP1",
                    "files": [
                      {
                        "name": "1x.webp",
                        "static_name": "1x_static.webp",
                        "width": 32,
                        "height": 32,
                        "frame_count": 58,
                        "format": "WEBP"
                      },
                      {
                        "name": "2x.webp",
                        "static_name": "2x_static.webp",
                        "width": 64,
                        "height": 64,
                        "frame_count": 58,
                        "format": "WEBP"
                      },
                      {
                        "name": "3x.webp",
                        "static_name": "3x_static.webp",
                        "width": 96,
                        "height": 96,
                        "frame_count": 58,
                        "format": "WEBP"
                      },
                      {
                        "name": "4x.webp",
                        "static_name": "4x_static.webp",
                        "width": 128,
                        "height": 128,
                        "frame_count": 58,
                        "format": "WEBP"
                      },
                      {
                        "name": "1x.avif",
                        "static_name": "1x_static.avif",
                        "width": 32,
                        "height": 32,
                        "frame_count": 58,
                        "format": "AVIF"
                      },
                      {
                        "name": "2x.avif",
                        "static_name": "2x_static.avif",
                        "width": 64,
                        "height": 64,
                        "frame_count": 58,
                        "format": "AVIF"
                      },
                      {
                        "name": "3x.avif",
                        "static_name": "3x_static.avif",
                        "width": 96,
                        "height": 96,
                        "frame_count": 58,
                        "format": "AVIF"
                      },
                      {
                        "name": "4x.avif",
                        "static_name": "4x_static.avif",
                        "width": 128,
                        "height": 128,
                        "frame_count": 58,
                        "format": "AVIF"
                      },
                      {
                        "name": "1x.gif",
                        "static_name": "1x_static.gif",
                        "width": 32,
                        "height": 32,
                        "frame_count": 58,
                        "format": "GIF"
                      },
                      {
                        "name": "2x.gif",
                        "static_name": "2x_static.gif",
                        "width": 64,
                        "height": 64,
                        "frame_count": 58,
                        "format": "GIF"
                      },
                      {
                        "name": "3x.gif",
                        "static_name": "3x_static.gif",
                        "width": 96,
                        "height": 96,
                        "frame_count": 58,
                        "format": "GIF"
                      },
                      {
                        "name": "4x.gif",
                        "static_name": "4x_static.gif",
                        "width": 128,
                        "height": 128,
                        "frame_count": 58,
                        "format": "GIF"
                      }
                    ]
                  }
                }
              }
            ]
          }
        }
        """;

    /// <summary><c>GET https://api.betterttv.net/3/cached/emotes/global</c></summary>
    public const string BttvGlobal = """
        [
          {
            "id": "54fa8f1401e468494b85b537",
            "code": ":tf:",
            "imageType": "png",
            "animated": false,
            "userId": "5561169bd6b9d206222a8c19",
            "modifier": false
          },
          {
            "id": "54fa8fce01e468494b85b53c",
            "code": "CiGrip",
            "imageType": "png",
            "animated": false,
            "userId": "5561169bd6b9d206222a8c19",
            "modifier": false
          },
          {
            "id": "566ca38765dbbdab32ec0560",
            "code": "SourPls",
            "imageType": "gif",
            "animated": true,
            "userId": "5561169bd6b9d206222a8c19",
            "modifier": false
          },
          {
            "id": "6468f7acaee1f7f47567708e",
            "code": "c!",
            "imageType": "png",
            "animated": false,
            "userId": "5561169bd6b9d206222a8c19",
            "modifier": true
          }
        ]
        """;

    /// <summary><c>GET https://api.betterttv.net/3/cached/users/twitch/22484632</c></summary>
    public const string BttvKanal = """
        {
          "id": "555943515393e61c772ee968",
          "bots": [
            "snusbot"
          ],
          "channelEmotes": [
            {
              "id": "5f3eb452b2efd65d77e867ed",
              "code": "forsenBlunder",
              "imageType": "png",
              "animated": false,
              "userId": "555943515393e61c772ee968"
            },
            {
              "id": "5f593428aa6fe06bfb601eb1",
              "code": "forsenBucket",
              "imageType": "png",
              "animated": false,
              "userId": "555943515393e61c772ee968"
            }
          ],
          "sharedEmotes": [
            {
              "id": "54fa92ee01e468494b85b553",
              "code": "RebeccaBlack",
              "imageType": "png",
              "animated": false,
              "user": {
                "id": "5561169bd6b9d206222a8c19",
                "name": "nightdev",
                "displayName": "NightDev",
                "providerId": "29045896"
              }
            },
            {
              "id": "55a24e1294dd94001ee86b39",
              "code": "RareParrot",
              "imageType": "gif",
              "animated": true,
              "user": {
                "id": "556a12b17f47f2681ba61eca",
                "name": "bolleknots",
                "displayName": "Bolleknots",
                "providerId": "61937071"
              }
            }
          ]
        }
        """;

    /// <summary><c>GET https://api.frankerfacez.com/v1/set/global</c></summary>
    public const string FfzGlobal = """
        {
          "default_sets": [
            3,
            1539687
          ],
          "sets": {
            "3": {
              "id": 3,
              "_type": 1,
              "title": "Global Emotes",
              "emoticons": [
                {
                  "id": 9,
                  "name": "ZrehplaR",
                  "height": 30,
                  "width": 33,
                  "public": false,
                  "hidden": true,
                  "modifier": false,
                  "modifier_flags": 0,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/9/1",
                    "2": "https://cdn.frankerfacez.com/emote/9/2",
                    "4": "https://cdn.frankerfacez.com/emote/9/4"
                  }
                },
                {
                  "id": 6,
                  "name": "YooHoo",
                  "height": 34,
                  "width": 28,
                  "public": false,
                  "hidden": false,
                  "modifier": false,
                  "modifier_flags": 0,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/6/1",
                    "2": "https://cdn.frankerfacez.com/emote/6/2",
                    "4": "https://cdn.frankerfacez.com/emote/6/4"
                  }
                }
              ]
            },
            "1532818": {
              "id": 1532818,
              "_type": 1,
              "title": "Subwoofer Emote Effects",
              "emoticons": [
                {
                  "id": 720507,
                  "name": "ffzHyper",
                  "height": 32,
                  "width": 32,
                  "public": false,
                  "hidden": false,
                  "modifier": true,
                  "modifier_flags": 12289,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/720507/1",
                    "2": "https://cdn.frankerfacez.com/emote/720507/2",
                    "4": "https://cdn.frankerfacez.com/emote/720507/4"
                  }
                }
              ]
            },
            "1539687": {
              "id": 1539687,
              "_type": 2,
              "title": "Emote Effects",
              "emoticons": [
                {
                  "id": 723890,
                  "name": "ffzW",
                  "height": 32,
                  "width": 32,
                  "public": false,
                  "hidden": false,
                  "modifier": true,
                  "modifier_flags": 9,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/723890/1",
                    "2": "https://cdn.frankerfacez.com/emote/723890/2",
                    "4": "https://cdn.frankerfacez.com/emote/723890/4"
                  }
                }
              ]
            }
          }
        }
        """;

    /// <summary><c>GET https://api.frankerfacez.com/v1/room/id/1142771286</c></summary>
    public const string FfzRaum = """
        {
          "room": {
            "_id": 1615447,
            "twitch_id": 1142771286,
            "id": "retrolivettv",
            "display_name": "retrolivettv",
            "set": 1615469
          },
          "sets": {
            "1615469": {
              "id": 1615469,
              "_type": 1,
              "title": "Channel: retrolivettv",
              "emoticons": [
                {
                  "id": 128054,
                  "name": "OMEGALUL",
                  "height": 32,
                  "width": 31,
                  "public": true,
                  "hidden": false,
                  "modifier": false,
                  "modifier_flags": 0,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/128054/1",
                    "2": "https://cdn.frankerfacez.com/emote/128054/2",
                    "4": "https://cdn.frankerfacez.com/emote/128054/4"
                  }
                },
                {
                  "id": 720706,
                  "name": "BOOBA",
                  "height": 28,
                  "width": 28,
                  "public": true,
                  "hidden": false,
                  "modifier": false,
                  "modifier_flags": 0,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/720706/1",
                    "2": "https://cdn.frankerfacez.com/emote/720706/2",
                    "4": "https://cdn.frankerfacez.com/emote/720706/4"
                  },
                  "animated": {
                    "1": "https://cdn.frankerfacez.com/emote/720706/animated/1",
                    "2": "https://cdn.frankerfacez.com/emote/720706/animated/2",
                    "4": "https://cdn.frankerfacez.com/emote/720706/animated/4"
                  }
                },
                {
                  "id": 758384,
                  "name": "Jamming",
                  "height": 28,
                  "width": 28,
                  "public": true,
                  "hidden": false,
                  "modifier": false,
                  "modifier_flags": 0,
                  "urls": {
                    "1": "https://cdn.frankerfacez.com/emote/758384/1",
                    "2": "https://cdn.frankerfacez.com/emote/758384/2",
                    "4": "https://cdn.frankerfacez.com/emote/758384/4"
                  },
                  "animated": {
                    "1": "https://cdn.frankerfacez.com/emote/758384/animated/1",
                    "2": "https://cdn.frankerfacez.com/emote/758384/animated/2",
                    "4": "https://cdn.frankerfacez.com/emote/758384/animated/4"
                  }
                }
              ]
            }
          }
        }
        """;
}
