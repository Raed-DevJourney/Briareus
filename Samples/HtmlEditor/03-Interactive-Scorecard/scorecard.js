const output = document.getElementById('score');
const button = document.getElementById('add-point');
let score = 0;

button.addEventListener('click', () => {
  score += 1;
  output.textContent = String(score);
});
