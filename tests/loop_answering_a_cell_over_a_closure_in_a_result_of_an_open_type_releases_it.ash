// expect: t2t1t4t5t205t7t2t2t2/not2t7nonot2t2t2t2t2t2;t2t1t4t5t205t6t2t2t2/t2t2t6nonot2t2t2t2t2;t2t1t4t5t205t5t2t2t2/not2t5nonot2t2t2t2;t2t1t4t1endt4t2t2t2/t2t2t1nonot2t2t2;t2t1t1t1endt3t2t2t2/not2t2nonot2t2;t2t1t1t1endt2t2t2t2/t2t2t2nonot2;not1t1t1endt1nonono/nonot1nono;
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

type Bx =
    | Bx(Unit -> Str)
    | No

let show b =
    match b with
        | Bx(f) -> f(Unit)
        | No -> "no"

type Pick(a) =
    | Left(Bx, Str)
    | Right(a)

let recursive exitCell i st (acc: Str) =
    if i == 0
    then Ok(st)
    else
        let f = mk(i)
        in
            let b = Bx(f)
            in
                if i == 2
                then Ok(b)
                else exitCell(i - 1)(st)(acc)

let recursive branchCell i st (acc: Str) =
    if i == 0
    then Ok(st)
    else
        let f = mk(i)
        in
            let b =
                if i % 3 == 0
                then No
                else Bx(f)
            in branchCell(i - 1)(b)(acc + show(st))

let recursive wrong i st =
    if i == 0
    then Error(st)
    else
        let f = mk(i)
        in
            let b = Bx(f)
            in
                if i == 4
                then Error(b)
                else wrong(i - 1)(b)

let recursive picked i st =
    if i == 0
    then Left(st)("end")
    else
        let f = mk(i)
        in
            let b = Bx(f)
            in
                if i == 5
                then
                    i + 200
                    |> tx
                    |> Left(b)
                else picked(i - 1)(b)

let once i =
    (let f = mk(i)
    in
        let b = Bx(f)
        in Ok(b))

let handOn i = exitCell(i)(No)("")

let ok r =
    match r with
        | Ok(b) -> show(b)
        | Error(_) -> "e"

let bad r =
    match r with
        | Ok(_) -> "o"
        | Error(b) -> show(b)

let left r =
    match r with
        | Left(b, s) -> show(b) + s
        | Right(_) -> "r"

let held i =
    (let r = exitCell(i)(No)("")
    in
        match r with
            | Ok(b) -> show(b) + show(b)
            | Error(_) -> "e")

let choose i =
    if i % 2 == 0
    then exitCell(i)(No)("")
    else Ok(No)

let pass i =
    (let r = handOn(i)
    in r)

let inArm i =
    match i with
        | 3 -> exitCell(i)(No)("")
        | 4 -> branchCell(i)(No)("")
        | _ -> once(i)

let recursive walk i acc =
    if i == 0
    then acc
    else
        let r = exitCell(i)(No)("")
        in walk(i - 1)(r)

let recursive all i acc =
    if i == 0
    then acc
    else all(i - 1)(exitCell(i)(No)("") :: acc)

let recursive join xs =
    match xs with
        | [] -> ""
        | r :: rest -> ok(r) + join(rest)

let recursive run i acc =
    if i == 0
    then acc
    else
        run(i - 1)(acc + ok(exitCell(i)(No)("")) + ok(branchCell(i)(No)("")) + bad(wrong(i)(No)) + left(picked(i)(No)) + ok(once(i)) + ok(handOn(i)) + held(i) + "/" + ok(choose(i)) + ok(pass(i)) + ok(inArm(i)) + ok(walk(i)(Ok(No))) + join(all(i)([])) + ";")

""
|> run(7)
|> Ashes.IO.print
