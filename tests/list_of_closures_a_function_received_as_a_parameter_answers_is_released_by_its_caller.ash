// expect: n2!,n1!/n2!,n3!h,n3!,n40!+n1!,n3!,n8!#n2!+n1!,n1!+n0!+n2!+n1!/n2!+n1!,n3!+n2!+n1!h,n3!+n2!,n40!+n1!,n3!+n2!+n1!,n8!#n1!+n6!,n1!+n6!/n1!+n6!,n3!+n8!h,n3!+n8!,n40!+n1!+n6!,n3!+n8!,n8!#,/,h,,n40!,,n8!=n2!n0#n2!+n1!+n0!n0#n0
// Functions stored in a list and applied by one that receives them: what they answer has an open type
// where the call is lowered, and turns out to be a list of closures, or a variant over one.
type Kept =
    | Kept(List(Unit -> Str), Str)
    | Bare

let tx i = "n" + Ashes.Text.fromInt(i)

let made i =
    (let s = tx(i)
    in
        given (u: Unit) -> s + "!")

let call (f: Unit -> Str) = f(Unit)

let show fs =
    fs
    |> Ashes.Collection.List.map(call)
    |> Ashes.Text.join("+")

let showK v =
    match v with
        | Kept(fs, s) -> show(fs) + s
        | Bare -> "bare"

let recursive read i n st =
    if i == n
    then st
    else read(i + 1)(n)([made(i)])

let recursive grow i n st =
    if i == n
    then st
    else grow(i + 1)(n)(made(i) :: st)

let recursive some i n st =
    if i == n
    then st
    else
        some(i + 1)(n)(if i % 2 == 0
        then st
        else [made(i), made(i + 5)])

let same i n st = st

let kept k i n st =
    i
    |> tx
    |> Kept(k(i)(n)([]))

let row run =
    (let a = run(1)(3)([])
    in show(a))

let pair run =
    (let a = run(1)(3)([])
    in
        let b = run(0)(2)(a)
        in show(b) + "/" + show(a))

let held run =
    (let a = run(1)(4)([])
    in Kept(a)("h"))

let later run =
    (let a = run(2)(4)([])
    in
        given (u: Unit) -> show(a))

let consed run =
    (let a = run(1)(2)([])
    in made(40) :: a)

let joined c run =
    (let a = run(1)(4)([])
    in
        if c
        then a
        else [made(8)])

let all run =
    [row(run), pair(run), run
    |> held
    |> showK, later(run)(Unit), run
    |> consed
    |> show, run
    |> joined(true)
    |> show, run
    |> joined(false)
    |> show] |> Ashes.Text.join(",")

let rowK run =
    (let a = run(0)(3)(Bare)
    in showK(a))

let lists =
    [read, grow, some, same]
    |> Ashes.Collection.List.map(all)
    |> Ashes.Text.join("#")

let variants =
    [kept(read), kept(grow), kept(same)]
    |> Ashes.Collection.List.map(rowK)
    |> Ashes.Text.join("#")

Ashes.IO.print(lists + "=" + variants)
