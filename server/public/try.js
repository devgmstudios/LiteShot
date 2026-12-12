// The practice page (/try): keeps the call, the chat and the support queue moving, so there's always something new
// on screen to capture. Everything on the page is made up. Motion starts paused when the system asks for less of it;
// the button turns it on or off either way.
{
  const page = document.querySelector('[data-try]');
  const button = document.querySelector('[data-try-motion]');
  if (page && button) {
    let running = !matchMedia('(prefers-reduced-motion: reduce)').matches;

    // The call: whoever is speaking gets the green outline, in turn.
    const people = [...page.querySelectorAll('.call figure:not(.you)')];
    let speaker = 0;
    setInterval(() => {
      if (!running || !people.length) return;
      people[speaker].classList.remove('speaking');
      speaker = (speaker + 1) % people.length;
      people[speaker].classList.add('speaking');
    }, 2200);

    // The chat: Maya types one message after another, each with something to hide in it.
    const typing = page.querySelector('[data-try-typing]');
    const lines = [
      'Sure, reach me at maya.l@example.org or +1 646 555 0123.',
      'Card for the renewal: 3782 822463 10005, expiring 05/27.',
      'Loop in daniel.reyes@example.com on the Bluefin thread.',
      "My desk line is (646) 555-0199 if email's slow.",
    ];
    let line = 0, chars = 0, wait = 0;
    setInterval(() => {
      if (!running || !typing) return;
      if (wait > 0) { wait--; return; }
      const text = lines[line];
      if (chars < text.length) {
        chars++;
        typing.textContent = text.slice(0, chars);
      } else {
        line = (line + 1) % lines.length;
        chars = 0;
        wait = 40; // about 2.4 s with the finished message on screen
      }
    }, 60);

    // The support queue scrolls up slowly and wraps around; the list is doubled so the wrap can't be seen.
    const tickets = page.querySelector('[data-try-tickets]');
    const list = tickets?.querySelector('ul');
    if (list) {
      for (const item of [...list.children]) {
        const copy = item.cloneNode(true);
        copy.setAttribute('aria-hidden', 'true');
        list.append(copy);
      }
      let last = 0, offset = 0;
      const step = (now) => {
        if (running && last) {
          offset += (now - last) * 0.02; // 20 px a second
          const half = list.scrollHeight / 2;
          if (offset >= half) offset -= half;
          tickets.scrollTop = offset;
        }
        last = now;
        requestAnimationFrame(step);
      };
      requestAnimationFrame(step);
    }

    const show = () => {
      button.textContent = running ? 'Pause motion' : 'Start motion';
      if (typing && !running && !typing.textContent.trim()) typing.textContent = lines[0];
    };
    button.addEventListener('click', () => { running = !running; show(); });
    if (typing && !running) typing.textContent = lines[0];
    show();
  }
}
