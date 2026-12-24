// expect: k4k4 k4k4k4. k4k4. k4k4 k11 8k4k4;-k3 -k3k3. -k3. k4k3 k3k3 8-k3;k2k2 k2k2k2. k2k2. k2k2 k9 8k2k2;k1k1 k1k1k1. -k1. k2k1 k1k1 8k1k1;
type Opt =
    | No
    | Bx(Unit -> Str)

let tx (i: Int) = "k" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let s = tx(i)
    in
        given (_u: Unit) -> s)

let run (b: Opt) =
    match b with
        | No -> "-"
        | Bx(f) -> f(Unit)

let recursive all (xs: List(Unit -> Str)) =
    match xs with
        | [] -> "."
        | f :: rest -> f(Unit) + all(rest)

let beside (i: Int) =
    (let f = mk(i)
    in
        let b =
            if i % 3 == 0
            then No
            else Bx(f)
        in Ok((b, f)))

let listed (i: Int) =
    (let f = mk(i)
    in
        let b =
            if i % 3 == 0
            then No
            else Bx(f)
        in Ok((b, [f, f])))

let shared (i: Int) =
    (let f = mk(i)
    in
        let fs = [f]
        in
            if i % 2 == 0
            then Ok((Bx(f), fs))
            else Ok((No, fs)))

let chosen (i: Int) =
    (let f = mk(i)
    in
        let b =
            if i % 3 == 0
            then No
            else Bx(f)
        in
            Ok((if i % 2 == 0
            then b
            else
                i + 1
                |> mk
                |> Bx, f)))

let failing (i: Int) =
    (let f = mk(i)
    in
        if i % 2 == 0
        then
            i + 7
            |> tx
            |> Error
        else Ok((Bx(f), f)))

let one r =
    match r with
        | Ok((b, f)) -> run(b) + f(Unit)
        | Error(_) -> "e"

let many r =
    match r with
        | Ok((b, fs)) -> run(b) + all(fs)
        | Error(_) -> "e"

let named r =
    match r with
        | Ok((b, f)) -> run(b) + f(Unit)
        | Error(message) -> message

let recursive go (i: Int) (acc: Str) =
    if i == 0
    then acc
    else
        let a = beside(i)
        in
            let b = listed(i)
            in
                let c = shared(i)
                in
                    let d = chosen(i)
                    in
                        let e = failing(i)
                        in
                            let between = tx(i + 500) + tx(i + 900)
                            in
                                go(i - 1)(acc + one(a) + " " + many(b) + " " + many(c) + " " + one(d) + " " + named(e) + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(between)) + one(a) + ";")

""
|> go(4)
|> Ashes.IO.print
