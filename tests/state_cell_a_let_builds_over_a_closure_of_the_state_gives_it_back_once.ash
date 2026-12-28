// expect: t900/t903 t800/t803 t700/t703 t600/t603 t500/t503#w/t903 r/t803 l/t703 t0/t603 t500/t503#w/t903 r/t803 l/t703 t0/t603 t500/t503#w/t903 r/t803 l/t703 t2/t5 t500/t503#w/t903 r/t803 l/t703l/t703 t24/t26 t500/t503#8029
type Run =
    | name: Str
    | go: Unit -> Str

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl)

let show v = v.name + "/" + v.go(Unit)

let recursive chosen i n st =
    if i == n
    then show(st)
    else
        let a = Run(name = "w", go = st.go)
        in
            chosen(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive renamed i n st =
    if i == n
    then show(st)
    else
        let a = Run(name = "r", go = st.go)
        in
            let b = a
            in
                renamed(i + 1)(n)(if i % 2 == 0
                then b
                else st)

let recursive leaves i n st =
    if i == n
    then show(st)
    else
        let a = Run(name = "l", go = st.go)
        in
            if i % 5 == 4
            then show(a) + show(st)
            else leaves(i + 1)(n)(a)

let recursive replaced i n st =
    if i == n
    then show(st)
    else
        let a = Run(name = tx(i), go = st.go)
        in
            if i % 3 == 1
            then replaced(i + 1)(n)(st)
            else
                if i % 3 == 0
                then replaced(i + 1)(n)(a)
                else
                    i
                    |> mk
                    |> replaced(i + 1)(n)

let recursive answers i n st =
    if i == n
    then st
    else
        let a = Run(name = st.name, go = st.go)
        in
            if i % 5 == 4
            then a
            else
                if i % 2 == 0
                then answers(i + 1)(n)(a)
                else answers(i + 1)(n)(st)

let walk n =
    Ashes.Text.join(" ")([900
    |> mk
    |> chosen(0)(n), 800
    |> mk
    |> renamed(0)(n), 700
    |> mk
    |> leaves(0)(n), 600
    |> mk
    |> replaced(0)(n), 500
    |> mk
    |> answers(0)(n)
    |> show])

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join("#")([walk(0), walk(1), walk(2), walk(3), walk(25)]) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
