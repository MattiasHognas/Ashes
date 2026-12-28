// expect: t900/t903:t901+t902/t901/t904:t902+t903 t800/t803:t801+t802 t700/t703:t701+t702 t600/t603:t601+t602#p/t0:t1+t2/t900/t903:t901+t902 l/t1+t2: f/t3!: q/t0t1+t2:#p/t0:t1+t2/t900/t903:t901+t902 l/t2+t3: f/t4!: q/t1t2+t3:#p/t2:t3+t4/p/t0:t1+t2 l/t3+t4: f/t5!: q/t2t3+t4:#p/t24:t25+t26/p/t22:t23+t24 l/t25+t26: f/t27!: q/t24t25+t26:#11601
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let texts v = Ashes.Text.join("+")(v)

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = [tx(i + 1), tx(i + 2)])

let show v = v.name + "/" + v.go(Unit) + ":" + texts(v.jobs)

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let recursive named i n st k =
    if i == n
    then show(st) + "/" + show(k)
    else
        named(i + 1)(n)(if i % 2 == 0
        then
            match op(i) with
                | Some(x) ->
                    let s = x.name
                    in
                        Run(name = "p", go = given (u: Unit) -> s, jobs = x.jobs)
                | None -> st
        else st)(if i % 2 == 0
        then st
        else k)

let recursive listed i n st =
    if i == n
    then show(st)
    else
        listed(i + 1)(n)(match op(i) with
            | Some(x) ->
                let s = x.jobs
                in
                    Run(name = "l", go = given (u: Unit) -> texts(s), jobs = [])
            | None -> st)

let recursive called i n st =
    if i == n
    then show(st)
    else
        called(i + 1)(n)(match op(i) with
            | Some(x) ->
                let f = x.go
                in
                    Run(name = "f", go = given (u: Unit) -> f(Unit) + "!", jobs = [])
            | None -> st)

let recursive paired i n st =
    if i == n
    then show(st)
    else
        paired(i + 1)(n)(match op(i) with
            | Some(x) ->
                let s = (x.name, x.jobs)
                in
                    Run(name = "q", go = given (u: Unit) ->
                        match s with
                            | (a, b) -> a + texts(b), jobs = [])
            | None -> st)

let walk n =
    Ashes.Text.join(" ")([901
    |> mk
    |> named(0)(n)(mk(900)), 800
    |> mk
    |> listed(0)(n), 700
    |> mk
    |> called(0)(n), 600
    |> mk
    |> paired(0)(n)])

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join("#")([walk(0), walk(1), walk(2), walk(3), walk(25)]) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
