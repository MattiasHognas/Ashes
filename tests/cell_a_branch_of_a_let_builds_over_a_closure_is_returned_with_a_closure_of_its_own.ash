// expect: no.t6t7.no.no.no;t5.t7t55.t5t6.t5.t14t5;t4.t6t54.t4.t4.t4;no.t3t4.no.no.no;t2.t4t52.t2t3.t2.t11t2;t1.t3t51.t1.t1.t1; t4.t4.6;no.no.6;t2.t2t3.6;t1.t1.6;
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

type Bx =
    | Bx(Unit -> Str)
    | Tw(Unit -> Str, Unit -> Str)
    | No

let show b =
    match b with
        | Bx(f) -> f(Unit)
        | Tw(f, g) -> f(Unit) + g(Unit)
        | No -> "no"

let shown r =
    match r with
        | Some(b) -> show(b)
        | None -> "none"

let named i =
    (let f = mk(i)
    in
        let b =
            if i % 3 == 0
            then No
            else Bx(f)
        in Some(b))

let fresh i (st: Unit -> Str) =
    (let b =
        if i % 3 == 0
        then
            i + 1
            |> mk
            |> Tw(mk(i))
        else
            Tw(mk(i + 2))(st)
    in Some(b))

let matched i =
    (let f = mk(i)
    in
        let b =
            match i % 3 with
                | 0 -> No
                | 1 -> Bx(f)
                | _ ->
                    i + 1
                    |> mk
                    |> Tw(f)
        in Some(b))

let whole i =
    if i % 3 == 0
    then No
    else
        i
        |> mk
        |> Bx

let boxed i (st: Unit -> Str) =
    (let b =
        if i % 3 == 0
        then No
        else
            if i % 3 == 1
            then
                i
                |> mk
                |> Bx
            else
                i
                |> mk
                |> Tw(st)
    in Ok(b))

let unboxed r =
    match r with
        | Ok(b) -> show(b)
        | Error(_) -> "error"

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + shown(named(i)) + "." + shown(i + 50
        |> mk
        |> fresh(i)) + "." + shown(matched(i)) + "." + show(whole(i)) + "." + unboxed(i + 9
        |> mk
        |> boxed(i)) + ";")

let recursive held i acc =
    if i == 0
    then acc
    else
        let a = named(i)
        in
            let b = matched(i)
            in
                let between = Ashes.Text.join("")([tx(i), tx(i + 1), tx(i + 2)])
                in
                    held(i - 1)(acc + shown(a) + "." + shown(b) + "." + Ashes.Text.fromInt(Ashes.Text.byteLength(between)) + ";")

Ashes.IO.print(total(6)("") + " " + held(4)(""))
