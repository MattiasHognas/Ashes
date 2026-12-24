// expect: t106t6t6t6t13t6not6t6t6t6t8t7;t105t5t55t5t12t5not5t5t5t5t5t6;t104t4t4t4t11t4t4t4t4t4t4t5t5;t103t3t53t3t10t3t3t3t3t3t3t5t4;t102t2t2t2t9t2not2t2t2t2t5t7;t101t1t51t1t8t1not1t1t1t1t5t7;
type Bx =
    | Bx(Unit -> Str)
    | No

type Hold =
    | Hold(Str, Unit -> Str)

type Rec =
    | name: Str
    | run: Unit -> Str

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show b =
    match b with
        | Bx(f) -> f(Unit)
        | No -> "no"

let hold i =
    (let s = tx(i + 100)
    in
        let f = mk(i)
        in
            let h = Hold(s)(f)
            in h)

let showHold h =
    match h with
        | Hold(s, f) -> s + f(Unit)

let two i =
    (let f = mk(i)
    in
        let g = mk(i + 50)
        in
            let a = Bx(f)
            in
                let b = Bx(g)
                in
                    if i % 2 == 0
                    then a
                    else b)

let list i =
    (let f = mk(i)
    in
        let xs = [f, f]
        in xs)

let rec1 i =
    (let f = mk(i)
    in
        let s = tx(i + 7)
        in
            let r = Rec(name = s, run = f)
            in
                if i > 900
                then r
                else
                    let q = 1
                    in r)

let arm i =
    (let f = mk(i)
    in
        let b = Bx(f)
        in
            match i with
                | 3 -> b
                | 4 ->
                    let z = i
                    in b
                | _ -> No)

let pr i =
    (let f = mk(i)
    in
        let p = (f, i)
        in p)

let mid i =
    (let f = mk(i)
    in
        let b = Bx(f)
        in
            let c =
                if i > 900
                then No
                else b
            in show(c) + show(b))

let alias i =
    (let f = mk(i)
    in
        let b = Bx(f)
        in
            let c = b
            in c)

let recursive early i n st =
    if i == n
    then st
    else
        let f = mk(i)
        in
            let b = Bx(f)
            in
                if i == 5
                then b
                else early(i + 1)(n)(b)

let recursive find xs st =
    match xs with
        | [] -> st
        | x :: rest ->
            let f = mk(x)
            in
                let b =
                    if x > 3
                    then Bx(f)
                    else No
                in
                    match b with
                        | No -> find(rest)(st)
                        | _ -> b

let headOf xs =
    match xs with
        | f :: _ -> f(Unit)
        | [] -> ""

let named r = r.name + r.run(Unit)

let firstOf p =
    match p with
        | (f, _) -> f(Unit)

let recursive run i acc =
    if i == 0
    then acc
    else
        run(i - 1)(acc + showHold(hold(i)) + show(two(i)) + headOf(list(i)) + named(rec1(i)) + show(arm(i)) + firstOf(pr(i)) + mid(i) + show(alias(i)) + show(early(i)(9)(No)) + show(find([1, 2, i + 1, 7])(No)) + ";")

""
|> run(6)
|> Ashes.IO.print
