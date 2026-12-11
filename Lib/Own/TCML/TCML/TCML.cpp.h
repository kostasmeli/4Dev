/* A Bison parser, made by GNU Bison 3.8.2.  */

/* Bison interface for Yacc-like parsers in C

   Copyright (C) 1984, 1989-1990, 2000-2015, 2018-2021 Free Software Foundation,
   Inc.

   This program is free software: you can redistribute it and/or modify
   it under the terms of the GNU General Public License as published by
   the Free Software Foundation, either version 3 of the License, or
   (at your option) any later version.

   This program is distributed in the hope that it will be useful,
   but WITHOUT ANY WARRANTY; without even the implied warranty of
   MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
   GNU General Public License for more details.

   You should have received a copy of the GNU General Public License
   along with this program.  If not, see <https://www.gnu.org/licenses/>.  */

/* As a special exception, you may create a larger work that contains
   part or all of the Bison parser skeleton and distribute that work
   under terms of your choice, so long as that work isn't itself a
   parser generator using the skeleton or a modified version thereof
   as a parser skeleton.  Alternatively, if you modify or redistribute
   the parser skeleton itself, you may (at your option) remove this
   special exception, which will cause the skeleton and the resulting
   Bison output files to be licensed under the GNU General Public
   License without this special exception.

   This special exception was added by the Free Software Foundation in
   version 2.2 of Bison.  */

/* DO NOT RELY ON FEATURES THAT ARE NOT DOCUMENTED in the manual,
   especially those whose name start with YY_ or yy_.  They are
   private implementation details that can be changed or removed.  */

#ifndef YY_TCML_TCML_CPP_H_INCLUDED
# define YY_TCML_TCML_CPP_H_INCLUDED
/* Debug traces.  */
#ifndef TCMLDEBUG
# if defined YYDEBUG
#if YYDEBUG
#   define TCMLDEBUG 1
#  else
#   define TCMLDEBUG 0
#  endif
# else /* ! defined YYDEBUG */
#  define TCMLDEBUG 0
# endif /* ! defined YYDEBUG */
#endif  /* ! defined TCMLDEBUG */
#if TCMLDEBUG
extern int TCMLdebug;
#endif

/* Token kinds.  */
#ifndef TCMLTOKENTYPE
# define TCMLTOKENTYPE
  enum TCMLtokentype
  {
    TCMLEMPTY = -2,
    TCMLEOF = 0,                   /* "end of file"  */
    TCMLerror = 256,               /* error  */
    TCMLUNDEF = 257,               /* "invalid token"  */
    STRING = 258,                  /* STRING  */
    INT_NUM = 259,                 /* INT_NUM  */
    BRACKET_OPEN = 260,            /* BRACKET_OPEN  */
    BRACKET_CLOSE = 261,           /* BRACKET_CLOSE  */
    SLASH = 262,                   /* SLASH  */
    IDENTIFIER = 263,              /* IDENTIFIER  */
    SET = 264,                     /* SET  */
    TCML = 265,                    /* TCML  */
    HEAD = 266,                    /* HEAD  */
    FRAME = 267,                   /* FRAME  */
    COMPONENT = 268,               /* COMPONENT  */
    BUTTON = 269,                  /* BUTTON  */
    SCROLL = 270,                  /* SCROLL  */
    EDIT = 271,                    /* EDIT  */
    LIST = 272,                    /* LIST  */
    COMBO = 273,                   /* COMBO  */
    TAB = 274,                     /* TAB  */
    TABCTRL = 275,                 /* TABCTRL  */
    GAUGE = 276,                   /* GAUGE  */
    IMAGELIST = 277,               /* IMAGELIST  */
    METER = 278,                   /* METER  */
    DEFINE = 279,                  /* DEFINE  */
    FONT = 280,                    /* FONT  */
    TIPFONT = 281,                 /* TIPFONT  */
    COLOR = 282,                   /* COLOR  */
    ESCAPEMENT = 283,              /* ESCAPEMENT  */
    ORIENTATION = 284,             /* ORIENTATION  */
    WEIGHT = 285,                  /* WEIGHT  */
    ITALIC = 286,                  /* ITALIC  */
    UNDERLINE = 287,               /* UNDERLINE  */
    STRIKEOUT = 288,               /* STRIKEOUT  */
    CHARSET = 289,                 /* CHARSET  */
    OUTPRECISION = 290,            /* OUTPRECISION  */
    CLIPPRECISION = 291,           /* CLIPPRECISION  */
    QUALITY = 292,                 /* QUALITY  */
    PITCHANDFAMILY = 293,          /* PITCHANDFAMILY  */
    FACENAME = 294,                /* FACENAME  */
    FACECLR = 295,                 /* FACECLR  */
    ID = 296,                      /* ID  */
    LCLICK = 297,                  /* LCLICK  */
    RCLICK = 298,                  /* RCLICK  */
    DBLCLICK = 299,                /* DBLCLICK  */
    LINEUP = 300,                  /* LINEUP  */
    LINEDOWN = 301,                /* LINEDOWN  */
    VSCROLL = 302,                 /* VSCROLL  */
    HSCROLL = 303,                 /* HSCROLL  */
    SELCHANGE = 304,               /* SELCHANGE  */
    TABACTIVE = 305,               /* TABACTIVE  */
    ENTER = 306,                   /* ENTER  */
    ESC = 307,                     /* ESC  */
    TEXT_DEF = 308,                /* TEXT_DEF  */
    SOUND = 309,                   /* SOUND  */
    HMARGINE = 310,                /* HMARGINE  */
    VMARGINE = 311,                /* VMARGINE  */
    POSX = 312,                    /* POSX  */
    POSY = 313,                    /* POSY  */
    WIDTH = 314,                   /* WIDTH  */
    HEIGHT = 315,                  /* HEIGHT  */
    DEFAULT = 316,                 /* DEFAULT  */
    DISABLE = 317,                 /* DISABLE  */
    ENABLE = 318,                  /* ENABLE  */
    ALIGN = 319,                   /* ALIGN  */
    BLT = 320,                     /* BLT  */
    DOWN = 321,                    /* DOWN  */
    UP = 322,                      /* UP  */
    HOVER = 323,                   /* HOVER  */
    UPLEFT = 324,                  /* UPLEFT  */
    DOWNRIGHT = 325,               /* DOWNRIGHT  */
    BAR = 326,                     /* BAR  */
    CARET = 327,                   /* CARET  */
    ITEM = 328,                    /* ITEM  */
    VERTICAL = 329,                /* VERTICAL  */
    DROP = 330,                    /* DROP  */
    DOWNLIST = 331,                /* DOWNLIST  */
    BTNTAB = 332,                  /* BTNTAB  */
    SUPER = 333,                   /* SUPER  */
    SUB = 334,                     /* SUB  */
    SUPERLEVEL = 335,              /* SUPERLEVEL  */
    TOOLTIP = 336,                 /* TOOLTIP  */
    PASSWORD = 337,                /* PASSWORD  */
    STATEBUTTON = 338,             /* STATEBUTTON  */
    TEST = 339                     /* TEST  */
  };
  typedef enum TCMLtokentype TCMLtoken_kind_t;
#endif

/* Value type.  */
#if ! defined TCMLSTYPE && ! defined TCMLSTYPE_IS_DECLARED
union TCMLSTYPE
{
#line 31 "TCML.y"

	char string_value[MAX_TCML_SYMBOL];
	int integer_value;

#line 161 "TCML.cpp.h"

};
typedef union TCMLSTYPE TCMLSTYPE;
# define TCMLSTYPE_IS_TRIVIAL 1
# define TCMLSTYPE_IS_DECLARED 1
#endif


extern TCMLSTYPE TCMLlval;


int TCMLparse (void);


#endif /* !YY_TCML_TCML_CPP_H_INCLUDED  */
