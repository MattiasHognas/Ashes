// expect: 7 7
import Ashes.IO as io
import Ashes.Number.Math as math
let divMod a b =
    (let q0 = a / b
    in
        let r0 = a - q0 * b
        in
            if r0 < 0
            then (q0 - 1, r0 + b)
            else (q0, r0))

let apply f =
    match f(17)(3) with
        | (q, r) -> q + r

let dm = math.divMod(17)(3)

let sum =
    match dm with
        | (q, r) -> q + r

io.print(Ashes.Text.fromInt(apply(divMod)) + " " + Ashes.Text.fromInt(sum))
