// expect: 5 48 6 16
let i = 3

let j = 7

let a = 5 * (i % 2)

let b = 24 * (j / 3)

let c = 20 / (j % 4)

let d = 100 % (j * 4)

Ashes.IO.print(Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(d))
