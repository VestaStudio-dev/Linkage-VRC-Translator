"""Posts the notes of a release in Discord.

Reads the release as JSON from `gh release view`. DISCORD_WEBHOOK is the address to post to and is never printed.
DISCORD_ROLE is the id of the role to notify, or empty. Without an address it only shows what it would post.
"""
import json
import os
import re
import sys
import urllib.error
import urllib.request

REPO = 'https://github.com/VestaStudio-dev/Linkage-VRC-Translator'
PICTURES = 'https://raw.githubusercontent.com/VestaStudio-dev/Linkage-VRC-Translator/main/'
MAKER = 'made by [［ʟɪɴᴋ］](https://vrchat.com/home/user/usr_23153c30-5000-426f-beba-41090be96a27)'
LONGEST = 3500  # Discord takes 4096 letters


def notes(body):
    """What is new, in every language that the notes have, without the checksums and how to install it."""
    body = re.sub(r'```.*?```', '', body.replace('\r\n', '\n'), flags=re.S)
    first, *others = re.split(r'\n-{3,}\n', body)
    new = re.search(r'^## What is new\s*\n(.*)', first, re.S | re.M)
    parts = [(new.group(1) if new else first).strip()] + [other.strip() for other in others]
    text = re.sub(r'\n{3,}', '\n\n', '\n\n'.join(part for part in parts if part))
    if len(text) > LONGEST:
        text = text[:LONGEST].rsplit('\n', 1)[0] + '\n…'
    return text


def message(release, role):
    version = release['tagName'].lstrip('v')
    links = f'**[⬇️ Download]({REPO}/releases/latest/download/Linkage-VRC-Translator-Setup.exe)** | [All versions]({REPO}/releases)'
    return {
        'username': 'Linkage VRC Translator',
        'avatar_url': PICTURES + 'src/Linkage/Art/chat.png',
        'content': (f'<@&{role}> ' if role else '') + f'🎉 **Linkage VRC Translator {version}** is out!',
        'embeds': [{
            'title': f'What is new in {version}',
            'url': release['url'],
            'description': notes(release['body']) + '\n\n' + links + '\n' + MAKER,
            'color': 0xFFA9D2,
            'image': {'url': PICTURES + 'docs/img/banner.en.webp'}}],
        # Whatever the notes say, nobody but that role is notified.
        'allowed_mentions': {'parse': [], 'roles': [role] if role else []}}


def main():
    release = json.load(sys.stdin)
    if release['isDraft']:
        sys.exit('This release is still a draft.')
    role = os.environ.get('DISCORD_ROLE', '').strip()
    if role and not role.isdigit():
        sys.exit('DISCORD_ROLE has to be the id of a role: only digits.')
    text = message(release, role)
    address = os.environ.get('DISCORD_WEBHOOK', '').strip()
    if not address:
        print('::notice::The secret DISCORD_WEBHOOK is missing, so nothing was posted. This would have been it:')
        print(json.dumps(text, ensure_ascii=False, indent=2))
        return
    try:
        request = urllib.request.Request(address, json.dumps(text).encode(), {
            'Content-Type': 'application/json', 'User-Agent': f'DiscordBot ({REPO}, 1.0)'})
        with urllib.request.urlopen(request, timeout=30) as answer:
            print('Posted:', answer.status)
    except urllib.error.HTTPError as error:
        sys.exit(f'Discord refused it: {error.code} {error.read().decode("utf-8", "replace")[:300]}')
    except (OSError, ValueError):  # Their texts can hold the address.
        sys.exit('Discord could not be reached. Is the secret DISCORD_WEBHOOK the whole address?')


if __name__ == '__main__':
    main()
