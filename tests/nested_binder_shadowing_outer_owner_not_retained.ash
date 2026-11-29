// expect: 65
let recursive build (n: Int) =
    if n == 0
    then []
    else "v" + Ashes.Text.fromInt(n) :: build(n - 1)

let outer (n: Int) =
    (let xs = build(n)
    in
        let pick ys =
            match ys with
                | [] -> ["none"]
                | xs :: _ -> [xs]
        in
            Ashes.Collection.List.length(pick(xs)) + Ashes.Collection.List.length(xs))

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else rounds(k - 1)(total + outer(k))

0
|> rounds(10)
|> Ashes.IO.print
