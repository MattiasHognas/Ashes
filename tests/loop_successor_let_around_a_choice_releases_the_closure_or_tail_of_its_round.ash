// expect: t2,t2,t90|t11#t90/t90/t90/t90/t91/t90|t4/t4/t90t1t2t2t4t4/t4/t4/#2248
let text i = "t" + Ashes.Text.fromInt(i)

let keeping s =
    given (u: Unit) -> s

let made i =
    i
    |> text
    |> keeping

let call (f: Unit -> Str) = f(Unit)

let list i =
    if i % 5 == 4
    then []
    else [made(i), made(i + 9)]

let show fs =
    fs
    |> Ashes.Collection.List.map(call)
    |> Ashes.Text.join(",")

let recursive newBesideOld i n st =
    if i == n
    then st
    else
        let r =
            if i % 2 == 0
            then
                let s = made(i)(Unit)
                in
                    given (u: Unit) -> s
            else st
        in newBesideOld(i + 1)(n)(r)

let recursive calledBesideOld i n st =
    if i == n
    then st
    else
        let r =
            if i % 3 == 0
            then st
            else
                let x = made(i)
                in
                    Unit
                    |> x
                    |> keeping
        in calledBesideOld(i + 1)(n)(r)

let recursive readBefore i n st acc =
    if i == n
    then acc + call(st)
    else
        let r =
            if i % 3 == 0
            then st
            else
                i
                |> text
                |> keeping
        in readBefore(i + 1)(n)(r)(acc + r(Unit))

let recursive twice i n st other =
    if i == n
    then call(st) + "/" + call(other)
    else
        let r =
            if i % 3 == 0
            then st
            else
                i
                |> text
                |> keeping
        in twice(i + 1)(n)(r)(r)

let recursive tails i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            tails(i + 1)(n)(let x = list(i)
            in
                match x with
                    | _ :: t -> t
                    | [] -> [])
        else tails(i + 1)(n)(st)

let all n =
    Ashes.Text.join("/")([90
    |> made
    |> newBesideOld(0)(n)
    |> call, 90
    |> made
    |> calledBesideOld(0)(n)
    |> call, readBefore(0)(n)(made(90))(""), 91
    |> made
    |> twice(0)(n)(made(90)), [made(90)]
    |> tails(0)(n)
    |> show])

let keptOnes =
    [90
    |> made
    |> newBesideOld(0)(4), 90
    |> made
    |> calledBesideOld(0)(4), 90
    |> made
    |> calledBesideOld(0)(1)]

let keptTails = tails(0)(4)([])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 50
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(all(i % 7)))

Ashes.IO.print(show(keptOnes) + "|" + show(keptTails) + "#" + all(0) + "|" + all(5) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
