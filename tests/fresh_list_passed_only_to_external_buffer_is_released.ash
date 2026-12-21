// A fresh counted list whose only use is a foreign buffer argument is released after the call; the
// foreign handle the function returns cannot hold an Ashes closure that read it.
// expect: 0
external type Cell
external calloc(Int, Int) -> Cell
external compareCells(FfiBuffer(Cell), FfiBuffer(Cell), Int) -> Int = "memcmp"
external findIn(FfiBuffer(Cell), Int, Int) -> Cell = "memchr"

let compare a b n = compareCells(a)(b)(n)

let wrap xs n = findIn(xs)(n)(8)

let recursive cells c n =
    if n == 0
    then []
    else
        let x =
            n
            |> (given (k) -> k + 1)
            |> (given (_) -> c)
        in x :: cells(c)(n - 1)

type Lit =
    | Lit(Str)

let build c i lit =
    match lit with
        | Lit(value) ->
            let n = Ashes.Text.length(value)
            in
                let xs = cells(c)(n)
                in
                    let s = wrap([c, wrap(xs)(0), c])(0)
                    in (i, compare([s])([s])(8))

let recursive loop c i acc =
    if i == 0
    then acc
    else
        match build(c)(i)(Lit("abc" + Ashes.Text.fromInt(i))) with
            | (_, x) -> loop(c)(i - 1)(acc + x)

0
|> loop(calloc(1)(1))(10)
|> Ashes.IO.print
