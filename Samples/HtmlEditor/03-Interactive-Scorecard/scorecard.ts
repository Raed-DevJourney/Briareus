const output = document.querySelector<HTMLOutputElement>('#score');
const button = document.querySelector<HTMLButtonElement>('#add-point');
let score: number = 0;

if (button && output) {
  button.addEventListener('click', () => {
    score += 1;
    output.value = String(score);
  });
}
