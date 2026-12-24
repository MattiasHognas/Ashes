// expect: 13t21123t21t21|t03123t0
let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let step (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let recursive go (i: Int) (f: Int -> Str) (g: Int -> Str) =
            if i <= 0
            then
                given (k: Int) -> f(k) + g(k)
            else
                let own = mk(i % 4)
                in
                    go(i - 1)(given (k: Int) -> own(k) + t)(f)
        in
            go(n)(given (k: Int) -> t + Ashes.Text.fromInt(k))(mk(2))(3) + t)

Ashes.IO.print(step(21) + "|" + step(0))
