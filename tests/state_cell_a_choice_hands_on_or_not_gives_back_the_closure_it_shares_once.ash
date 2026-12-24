// expect: t900/t903:t901/k0 t800/t803:t801/k0 t700/t703:t701/k0#w/t903:t900,t901/t900/t903:t901 w/t803:t800,t801/k/t803:t800,t801 w/t703:/t700/t703:t701#w/t903:t900,t901/w/t903:t900,t901 w/t803:t800,t801/k/t803:w,t800,t801 t1/t4:t2/w/t703:#w/t903:w,t900,t901/w/t903:t900,t901 w/t803:w,t800,t801/k/t803:w,t800,t801 w/t4:/t1/t4:t2#w/t903:w,w,w,w,w,w,w,w,w,w,w,w,t900,t901/w/t903:w,w,w,w,w,w,w,w,w,w,w,t900,t901 w/t803:w,w,w,w,w,w,w,w,w,w,w,w,t800,t801/k/t803:w,w,w,w,w,w,w,w,w,w,w,w,t800,t801 w/t26:/t23/t26:t24#17087
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = [tx(i + 1)])

let show v = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive reads i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        let a = Run(name = "w", go = st.go, jobs = st.name :: st.jobs)
        in
            reads(i + 1)(n)(if i % 2 == 0
            then a
            else st)(given (j: Int) -> show(st))

let recursive turns i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        let a = Run(name = "w", go = st.go, jobs = st.name :: st.jobs)
        in
            if i % 3 == 2
            then
                turns(i + 1)(n)(if i % 2 == 0
                then a
                else st)(k)
            else
                turns(i + 1)(n)(if i % 2 == 0
                then a
                else st)(given (j: Int) -> show(Run(name = "k", go = st.go, jobs = st.name :: st.jobs)))

let recursive fresh i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        let a = Run(name = "w", go = st.go, jobs = [])
        in
            fresh(i + 1)(n)(if i % 2 == 0
            then a
            else
                if i % 3 == 0
                then Run(name = "z", go = st.go, jobs = [tx(i)])
                else mk(i))(given (j: Int) -> show(st))

let walk n =
    (let k0 =
        given (j: Int) -> "k0"
    in
        Ashes.Text.join(" ")([reads(0)(n)(mk(900))(k0), turns(0)(n)(mk(800))(k0), fresh(0)(n)(mk(700))(k0)]))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join("#")([walk(0), walk(1), walk(2), walk(3), walk(25)]) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
