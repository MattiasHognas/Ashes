// expect: c299 cfg9 1000

type Box(a) =
    | Empty
    | Full(a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show b =
    match b with
        | Empty -> "empty"
        | Full((s, k)) -> s + Ashes.Text.fromInt(k)

type Cfg =
    | name: Str
    | step: Int

let recursive loop n (cfg: Cfg) last =
    if n == 0
    then last
    else
        let next =
            match last with
                | Empty -> Full((cfg.name, 0))
                | Full((s, k)) ->
                    if k % 7 == 0
                    then Full((cfg.name, k + cfg.step))
                    else Full((s, k + 1))
        in loop(n - 1)(Cfg(name = "c" + Ashes.Text.fromInt(n), step = 1))(next)

let cfg = Cfg(name = "cfg" + Ashes.Text.fromInt(9), step = 1)

let r = loop(100)(cfg)(Empty)

let junk = churn(1000)([])

Ashes.IO.print(show(r) + " " + cfg.name + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
