// expect: H:a M:some B:b deep k 1000
type Box(a) =
    | Box(a)

type Opt(a) =
    | Here(a)
    | There(Opt(Maybe(a)))

type Boxed(a) =
    | Plain(a)
    | Wrapped(Boxed(Box(a)))

type Holder =
    | kept: Opt(Str)
    | boxed: Boxed(Str)
    | name: Str

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let describeOpt t =
    match t with
        | Here(s) -> "H:" + s
        | There(Here(Some(s))) -> "M:" + s
        | There(Here(None)) -> "M:none"
        | There(There(_)) -> "deep"

let describeBoxed t =
    match t with
        | Plain(s) -> "P:" + s
        | Wrapped(Plain(Box(s))) -> "B:" + s
        | Wrapped(Wrapped(_)) -> "deep"

let holder = Holder(kept = There(Here(Some("so" + "me"))), boxed = Wrapped(Plain(Box("b"))), name = "k")

let deep = Wrapped(Wrapped(Plain(Box(Box("c")))))

let noise = churn(1000)
in
    Ashes.IO.print(describeOpt(Here("a")) + " " + describeOpt(holder.kept) + " " + describeBoxed(holder.boxed) + " " + describeBoxed(deep) + " " + holder.name + " " + Ashes.Text.fromInt(len(noise)))
