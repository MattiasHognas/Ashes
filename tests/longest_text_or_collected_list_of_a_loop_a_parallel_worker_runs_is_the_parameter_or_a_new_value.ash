// expect: ,b|l,fews,124,pq/1,b|l,fews,124,pxq/1+,b|l,few12,124,qxq/1+,b|lit,few12,124,pxp/1+,12!|11!,121110,124,pq/
// A loop hands on its own parameter, a name it matched or a value it built, and returns such a choice,
// in functions parallel workers run. The results are read after 200 further allocations.
// Outside the general contract: some of the closures are not released.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

let recursive longest (best: Str) (xs: List(Str)) =
    match xs with
        | [] -> best
        | x :: rest ->
            longest(if Ashes.Text.length(x) > Ashes.Text.length(best)
            then x
            else
                if Ashes.Text.length(best) == 1
                then best + "+"
                else best)(rest)

let recursive pick (best: Str) (last: Str) (xs: List(Str)) =
    match xs with
        | [] -> best + "|" + last
        | x :: rest ->
            let kept =
                if Ashes.Text.length(x) > 1
                then x + "!"
                else best
            in
                pick(kept)(if Ashes.Text.length(kept) > 2
                then best
                else
                    if x == "3"
                    then "lit"
                    else Ashes.Text.trim(" " + last + " "))(rest)

let recursive collect (acc: List(Str)) (seen: List(Str)) (xs: List(Str)) =
    match xs with
        | [] ->
            if Ashes.Text.length(joinAll("")(acc)) > 4
            then acc
            else "few" :: seen
        | x :: rest ->
            collect(if Ashes.Text.length(x) > 1
            then x :: acc
            else acc)(if x == "2"
            then texts(2)([])
            else seen)(rest)

let recursive choose (f: Int -> Str) (g: Int -> Str) (i: Int) =
    if i <= 0
    then
        if f(0) == g(0)
        then f
        else mk(2)
    else
        choose(if i % 3 == 0
        then mk(i % 4)
        else f)(if i % 2 == 0
        then f
        else
            given (k: Int) -> "n" + Ashes.Text.fromInt(k + i))(i - 1)

let recursive swap (a: Str) (b: Str) (i: Int) =
    if i <= 0
    then [a, b]
    else
        swap(if i % 2 == 0
        then b
        else a + "x")(if i % 3 == 0
        then a
        else b)(i - 1)

let run (n: Int) =
    (let xs = texts(n % 14)([])
    in
        let l = longest("")(xs)
        in
            let p = pick("b")("l")(xs)
            in
                let c = collect([])(["s"])(xs)
                in
                    let f =
                        choose(mk(1))(mk(3))(n % 9)
                    in
                        settle(200)("") + l + "," + p + "," + joinAll("")(c) + "," + f(4) + "," + joinAll("")(swap("p")("q")(n % 8)))

let recursive slashed (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> slashed(acc + x + "/")(rest)

let ys = Ashes.Task.Parallel.map(run)([0, 1, 2, 3, 40])

ys
|> slashed("")
|> Ashes.IO.print
