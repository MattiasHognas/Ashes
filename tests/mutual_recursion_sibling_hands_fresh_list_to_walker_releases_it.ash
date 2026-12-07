// expect: 30
let recursive build (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive walk (temps: List(Int)) (k: Int) =
    match temps with
        | [] -> k
        | t :: rest -> walk(rest)(k + t)
and start (n: Int) (k: Int) =
    match build(n)([]) with
        | [] -> k
        | temps -> walk(temps)(k)

let recursive go (i: Int) (n: Int) =
    if i == 0
    then n
    else go(i - 1)(n + start(1)(0))

0
|> go(30)
|> Ashes.IO.print
