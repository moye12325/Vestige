'use strict';
const $ = selector => document.querySelector(selector);
const motion = !matchMedia('(prefers-reduced-motion: reduce)').matches;
const menu = $('#menu');
function toggleMenu(open) {
  menu.setAttribute('aria-expanded', open);
  $('#nav').classList.toggle('visible', open);
}
menu.onclick = () => toggleMenu(menu.getAttribute('aria-expanded') !== 'true');
document.addEventListener('click', event => {
  if (!menu.contains(event.target)) toggleMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && $('#nav').classList.contains('visible')) {
    toggleMenu(false);
    menu.focus();
  }
});

const thumbs = [...document.querySelectorAll('.thumb')];
const photo = $('.hero-photo');
let selected = 0;
function selectPhoto(index) {
  selected = (index + thumbs.length) % thumbs.length;
  thumbs.forEach((button, i) => button.setAttribute('aria-pressed', i === selected));
  const active = thumbs[selected];
  const file = `assets/${active.dataset.photo}`;
  $('picture source').srcset = `${file}-mobile.webp`;
  photo.src = `${file}.webp`;
  photo.alt = active.firstElementChild.alt;
  $('#count').textContent = String(selected + 1).padStart(2, '0');
  if (motion) photo.decode().then(() => photo.animate([{opacity:.6},{opacity:1}], {duration:350})).catch(() => {});
}
thumbs.forEach((button, i) => button.onclick = () => selectPhoto(i));
$('#prev').onclick = () => selectPhoto(selected - 1);
$('#next').onclick = () => selectPhoto(selected + 1);

const workspace = $('#workspace');
const steps = [...document.querySelectorAll('.steps details')];
steps.forEach(step => step.ontoggle = () => {
  if (!step.open) return;
  workspace.src = `assets/${step.dataset.image}.webp`;
  workspace.alt = step.querySelector('summary').textContent;
});

// The same stills and durations as the README GIF, loaded only on request.
const tour = [
  ['review',1600,0], ['pick0',800,0], ['pick1',1200,0], ['compare',2500,1],
  ['input',1400,2], ['edit',2800,2], ['frame',2300,3], ['finish',2400,3]
];
const dialog = $('dialog');
const image = $('dialog img');
const pause = $('#pause');
let timer, frame;
function stop() {
  clearTimeout(timer);
  timer = null;
  pause.textContent = pause.dataset.play;
}
function play() {
  const [file, duration, step] = tour[frame];
  image.src = `assets/${file}.webp`;
  image.alt = steps[step].querySelector('summary').textContent;
  pause.textContent = pause.dataset.pause;
  timer = setTimeout(() => {
    frame = (frame + 1) % tour.length;
    if (frame) play(); else stop();
  }, duration);
}
$('#play').onclick = () => {
  frame = 0;
  $('.transport').hidden = false;
  dialog.showModal();
  tour.forEach(([file]) => {new Image().src = `assets/${file}.webp`;});
  play();
};
pause.onclick = () => timer ? stop() : play();
$('#zoom').onclick = () => {
  image.src = workspace.src;
  image.alt = workspace.alt;
  $('.transport').hidden = true;
  dialog.showModal();
};
$('#close').onclick = () => dialog.close();
dialog.onclick = event => { if (event.target === dialog) dialog.close(); };
dialog.onclose = stop;

const copy = $('#copy');
const label = copy.innerHTML;
let reset;
copy.onclick = async () => {
  try {
    await navigator.clipboard.writeText($('pre').textContent);
    copy.textContent = copy.dataset.done;
  } catch {
    getSelection().selectAllChildren($('pre'));
    copy.textContent = copy.dataset.failed;
  }
  clearTimeout(reset);
  reset = setTimeout(() => { copy.innerHTML = label; }, 3000);
};

// Rows are baked into both pages; JS only narrows the public list.
const list = $('#camera-list');
const samples = [...list.children];
const brand = $('#brand');
const search = $('#camera-search');
const normalize = text => text.toLowerCase().replace(/[\s#._-]+/g, '');
for (const name of new Set(samples.map(item => item.dataset.brand))) {
  brand.add(new Option(name, name));
}
function filterSamples() {
  const query = normalize(search.value);
  let count = 0;
  for (const item of samples) {
    item.hidden = Boolean((brand.value && brand.value !== item.dataset.brand) ||
      !normalize(item.textContent).includes(query));
    if (!item.hidden) count++;
  }
  $('.results output').value = document.documentElement.lang === 'en'
    ? `${count} of ${samples.length} samples` : `样片 ${count} / ${samples.length}`;
  $('#no-camera').hidden = count !== 0;
  list.hidden = count === 0;
  list.scrollTop = 0;
}
brand.onchange = search.oninput = filterSamples;
$('#reset-camera').onclick = () => {
  brand.value = search.value = '';
  filterSamples();
  search.focus();
};
$('.filters').hidden = $('.results').hidden = false;
filterSamples();
$('#long-tour').onclick = () => dialog.close();
